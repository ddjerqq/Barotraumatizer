using System.Diagnostics;
using System.Text.Json;
using Barotraumatizer.Chunk;
using Barotraumatizer.Embed;
using Barotraumatizer.Parsing;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;
using Pgvector;

namespace Barotraumatizer.Retrieve;

public sealed class RetrievePipeline(IServiceScopeFactory ispFactory, ILogger<RetrievePipeline> logger) : BackgroundService
{
    private const string SourcePath = "C:/Users/user/RiderProjects/Barotraumatizer/data/parsed";

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        outer: while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = ispFactory.CreateAsyncScope();
                await using var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                var parser = scope.ServiceProvider.GetRequiredService<SemanticMediaWikiParser>();
                var embedder = scope.ServiceProvider.GetRequiredService<TextEmbedder>();

                var (totalCount, newArticles) = await GetNewArticlesAsync(db, ct);
                if (newArticles.Count == 0)
                {
                    logger.LogWarning("No new articles to process");
                    break outer;
                }

                var processedTotal = totalCount - newArticles.Count;
                var sessionProcessed = 0;
                var sessionSw = Stopwatch.StartNew();

                foreach (var rawArticle in newArticles)
                {
                    if (rawArticle.Version == null)
                    {
                        logger.LogWarning("Skipping {Slug} because it has no version", rawArticle.Slug);
                        continue;
                    }
                    
                    if (rawArticle.Content.Length > 8_000)
                    {
                        logger.LogWarning("Skipping {Slug} because it has content length of {rawContentLength} (larger than configured limit 8,000)", rawArticle.Slug, rawArticle.Content.Length);
                        continue;
                    }
                    
                    var sw = Stopwatch.StartNew();
                    logger.LogInformation("Start processing {Slug} with content length of {rawContentLength}", rawArticle.Slug, rawArticle.Content.Length);

                    var cleanContent = await parser.ParseAsync(rawArticle.Slug, rawArticle.Content, ct);
                    var article = new Article
                    {
                        Slug = rawArticle.Slug,
                        Version = rawArticle.Version,
                        Url = rawArticle.Url,
                        RawContent = rawArticle.Content,
                        CleanContent = cleanContent,
                        Categories = rawArticle.Categories,
                        Metadata = rawArticle.Metadata,
                        UpdatedAt = DateTime.UtcNow,
                    };

                    var score = await parser.ScoreAsync(article.Slug, article.RawContent, article.CleanContent, ct);
                    article.Metadata["barotraumatizer:internal:parser_score"] = score.ToString();

                    var chunks = MarkdownSemanticChunker.Chunk(article.CleanContent);
                    if (chunks.Count > 0)
                    {
                        var embeddings = await Task.WhenAll(chunks.Select(c => embedder.EmbedTextAsync(c, ct)));
                        article.Chunks = chunks.Zip(embeddings).Select(pair => new ArticleChunk
                        {
                            Chunk = pair.First,
                            Embedding = new Vector(pair.Second),
                            ArticleSlug = article.Slug,
                            Article = article,
                        }).ToList();
                    }

                    await db.Articles.AddAsync(article, ct);
                    await db.SaveChangesAsync(ct);
                    db.ChangeTracker.Clear(); // keep memory flat across 1,230 articles

                    sw.Stop();
                    processedTotal++;
                    sessionProcessed++;

                    var remaining = totalCount - processedTotal;
                    var avgSeconds = sessionSw.Elapsed.TotalSeconds / sessionProcessed;
                    var eta = TimeSpan.FromSeconds(remaining * avgSeconds);
                    var pct = totalCount > 0 ? (double)processedTotal / totalCount * 100 : 100;

                    logger.LogInformation(
                        "[{Done}/{Total} | {Pct:F1}%] {Slug} ({ElapsedMs}ms, score {Score}/10, {Chunks} chunks) | Remaining: {Remaining} | ETA: {Eta}",
                        processedTotal, totalCount, pct, article.Slug, sw.ElapsedMilliseconds,
                        score, article.Chunks.Count, remaining, $"{(int)eta.TotalHours:D2}h {eta.Minutes:D2}m {eta.Seconds:D2}s");
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "An error occurred while retrieving raw wiki content.");
                await Task.Delay(TimeSpan.FromSeconds(5), ct);
            }
        }
    }

    private static async Task<(int TotalCount, List<RetrievedWikiArticle> NewArticles)> GetNewArticlesAsync(AppDbContext db, CancellationToken ct)
    {
        var allSlugs = await db.Articles.Select(x => x.Slug).ToHashSetAsync(ct);
        List<RetrievedWikiArticle> newArticles = [];
        var totalCount = 0;

        foreach (var file in Directory.EnumerateFiles(SourcePath, "*.json"))
        {
            var json = await File.ReadAllTextAsync(file, ct);
            var article = JsonSerializer.Deserialize<RetrievedWikiArticle>(json);
            if (article is null) continue;

            totalCount++;
            if (!allSlugs.Contains(article.Slug))
                newArticles.Add(article);
        }

        return (totalCount, newArticles);
    }
}