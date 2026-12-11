using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Barotraumatizer.Embed;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Barotraumatizer.Generate;

public record struct GenerationStep(string Text, TimeSpan StepTime, bool IsFinal, bool IsImage = false);

public sealed partial class BarotraumaRagAgent(
    IChatClient chatClient,
    TextEmbedder embedder,
    AppDbContext db,
    ILogger<BarotraumaRagAgent> logger)
{
    public async IAsyncEnumerable<GenerationStep> QueryAsync(string query, [EnumeratorCancellation] CancellationToken ct = default)
    {
        var sw = Stopwatch.StartNew();

        yield return new GenerationStep($"Start processing query: '{query}'", sw.Elapsed, false);
        
        // 1. Analyze & Route
        var strategy = await AnalyzeStrategy(query, ct);
        yield return new GenerationStep($"Analyzed strategy for query enhancement. Selected strategy: {strategy}", sw.Elapsed, false);

        // 2. Enhance query (always includes original query + enhanced variants/HyDE doc)
        var searchInputs = await EnhanceQuery(query, strategy, ct);
        yield return new GenerationStep($"Enhanced query into {searchInputs.Length} search inputs.", sw.Elapsed, false);

        // 3. Retrieve chunks (embed each item in searchInputs, vector search, RRF/dedupe)
        var chunks = await RetrieveChunks(searchInputs, ct);
        yield return new GenerationStep($"Retrieved {chunks.Count} chunks.", sw.Elapsed, false);

        // 4. Rerank & Relevance gate
        var scoredChunks = await RerankChunks(query, chunks, ct);
        yield return new GenerationStep($"Reranked chunks. Selected {scoredChunks.Count} most relevant chunks.", sw.Elapsed, false);

        // 4.1 Extract image from the chunks, if it exists
        var wikiImage = ExtractFirstWikiImageUrl(scoredChunks);
        if (wikiImage is not null)
        {
            yield return new GenerationStep(wikiImage, sw.Elapsed, false, true);
        }

        if (chunks.Count == 0)
        {
            yield return new GenerationStep("No relevant chunks found for the query. Unable to generate an answer.", sw.Elapsed, true);
            yield break;
        }

        // 5. Augment
        var augmentedPrompt = AugmentChunksIntoQuery(query, scoredChunks);
        yield return new GenerationStep("Augmented query with context from retrieved chunks.\nGenerating answer.", sw.Elapsed, false);

        // 6. Generate
        var answer = await GenerateAnswer(augmentedPrompt, ct);
        logger.LogInformation("Query '{Query}' completed in {Elapsed}ms", query, sw.ElapsedMilliseconds);
        yield return new GenerationStep(answer, sw.Elapsed, true);
    }

    internal async Task<string> AnalyzeStrategy(string query, CancellationToken ct = default)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, BarotraumaRagAgent.QueryAnalyzerSystemPrompt),
            new(ChatRole.User, query),
        ];

        var options = new ChatOptions
        {
            ModelId = "qwen3:14b",
            Temperature = 0.0f,
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                ["num_ctx"] = 8192,
                ["num_gpu"] = 999,
                ["think"] = false,
                ["keep_alive"] = "10m",
            },
        };

        var sw = Stopwatch.StartNew();
        var response = await chatClient.GetResponseAsync(messages, options, ct);
        var strategy = response.Text.Trim().Trim('"').ToLowerInvariant();
        logger.LogInformation("Analyzed {Query} -> {Strategy} in {Elapsed}ms", query, strategy, sw.ElapsedMilliseconds);

        HashSet<string> validStrategies = ["none", "multi_query", "hyde", "expansion", "step_back"];
        if (!validStrategies.Contains(strategy))
        {
            logger.LogWarning("Unexpected strategy '{Strategy}' for query '{Query}', falling back to 'none'", strategy, query);
            return "none";
        }

        return strategy;
    }

    internal async Task<string[]> EnhanceQuery(string query, string strategy, CancellationToken ct = default)
    {
        if (strategy == "none")
            return [query];

        List<ChatMessage> messages =
        [
            new(ChatRole.System, BarotraumaRagAgent.EnhanceSystemPrompt),
            new(ChatRole.User, $"Strategy: {strategy}\nQuery: {query}"),
        ];

        var options = new ChatOptions
        {
            ModelId = "qwen3:14b",
            Temperature = 0.2f,
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                ["num_ctx"] = 8192,
                ["num_gpu"] = 999,
                ["think"] = false,
                ["keep_alive"] = "10m",
            },
        };

        var sw = Stopwatch.StartNew();
        var response = await chatClient.GetResponseAsync(messages, options, ct);
        logger.LogInformation("Enhanced ({Strategy}) {Query} -> {Result} in {Elapsed}ms", strategy, query, response.Text, sw.ElapsedMilliseconds);

        var enhanced = JsonSerializer.Deserialize<string[]>(response.Text) ?? throw new InvalidOperationException($"Unexpected response format: {response.Text}");

        return [query, .. enhanced];
    }

    internal async Task<List<AgentRetrievedChunk>> RetrieveChunks(string[] searchInputs, CancellationToken ct = default)
    {
        const double rrfK = 60.0;
        var sw = Stopwatch.StartNew();

        // Run sequentially because EF Core DbContext is not thread-safe
        var vectorHitLists = await RetrieveChunksVector(searchInputs, ct);
        var keywordHits = await RetrieveChunksKeyword(searchInputs[0], ct);

        var fused = new Dictionary<int, AgentRetrievedChunk>();

        foreach (var vectorHits in vectorHitLists)
            MergeRankedHits(vectorHits);

        MergeRankedHits(keywordHits);

        var results = fused.Values
            .OrderByDescending(c => c.RrfScore)
            .ThenBy(c => c.BestDistance)
            .Take(25)
            .ToList();

        logger.LogInformation(
            "Retrieved {Count} unique chunks ({VectorLists} vector + 1 keyword) in {Elapsed}ms",
            results.Count, vectorHitLists.Count, sw.ElapsedMilliseconds);

        return results;

        void MergeRankedHits(IReadOnlyList<ChunkSearchHit> hits)
        {
            for (var rank = 0; rank < hits.Count; rank++)
            {
                var hit = hits[rank];
                var rrfContribution = 1.0 / (rrfK + rank + 1);

                if (fused.TryGetValue(hit.Id, out var existing))
                {
                    fused[hit.Id] = existing with
                    {
                        RrfScore = existing.RrfScore + rrfContribution,
                        BestDistance = Math.Min(existing.BestDistance, hit.Distance),
                    };
                }
                else
                {
                    fused[hit.Id] = new AgentRetrievedChunk(
                        hit.ArticleSlug,
                        hit.ArticleUrl,
                        hit.Chunk,
                        rrfContribution,
                        hit.Distance);
                }
            }
        }
    }

    private async Task<List<List<ChunkSearchHit>>> RetrieveChunksVector(string[] searchInputs, CancellationToken ct)
    {
        var embeddings = await Task.WhenAll(searchInputs.Select(q => embedder.EmbedTextAsync(q, ct)));
        var allHits = new List<List<ChunkSearchHit>>(embeddings.Length);

        foreach (var rawEmbedding in embeddings)
        {
            var vector = new Vector(rawEmbedding);

            var hits = await db.ArticleChunks
                .AsNoTracking()
                .OrderBy(c => c.Embedding.CosineDistance(vector))
                .Select(c => new ChunkSearchHit(
                    c.Id,
                    c.ArticleSlug,
                    c.Article.Url,
                    c.Chunk,
                    c.Embedding.CosineDistance(vector)))
                .Take(10)
                .ToListAsync(ct);

            allHits.Add(hits);
        }

        return allHits;
    }

    private async Task<List<ChunkSearchHit>> RetrieveChunksKeyword(string query, CancellationToken ct)
    {
        var terms = ExtractQueryTerms(query);
        if (terms.Length == 0)
            return [];

        var orQuery = string.Join(" OR ", terms);

        var hits = await db.ArticleChunks
            .AsNoTracking()
            .Where(c => EF.Functions.ToTsVector("english", c.ArticleSlug.Replace("_", " ") + " " + c.Chunk)
                .Matches(EF.Functions.WebSearchToTsQuery("english", orQuery)))
            .Select(c => new
            {
                c.Id,
                c.ArticleSlug,
                c.Article.Url,
                c.Chunk,
                Rank = EF.Functions.ToTsVector("english", c.ArticleSlug.Replace("_", " ") + " " + c.Chunk)
                           .Rank(EF.Functions.WebSearchToTsQuery("english", orQuery))
                       + (terms.Any(t => c.ArticleSlug.ToLower().Contains(t)) ? 1.0f : 0.0f),
            })
            .OrderByDescending(c => c.Rank)
            .Take(15)
            .ToListAsync(ct);

        return hits
            .Select(h => new ChunkSearchHit(h.Id, h.ArticleSlug, h.Url, h.Chunk, 1.0))
            .ToList();
    }

    internal async Task<List<AgentRetrievedChunkRerankedScore>> RerankChunks(string query, List<AgentRetrievedChunk> chunks, CancellationToken ct = default)
    {
        const int minScore = 5;
        const int maxKept = 8;
        const int maxPerArticle = 2;

        if (chunks.Count == 0)
            return [];

        var sw = Stopwatch.StartNew();

        var llmScores = await RerankLlm(query, chunks, ct);
        var keywordScores = RerankKeyword(query, chunks);

        var merged = new List<AgentRetrievedChunkRerankedScore>(chunks.Count);

        for (var i = 0; i < chunks.Count; i++)
        {
            // 80% LLM semantic judgment + 20% exact title/keyword match
            var combinedScore = (int)Math.Round(llmScores[i] * 0.8 + keywordScores[i] * 0.2);
            combinedScore = Math.Clamp(combinedScore, 0, 10);

            if (combinedScore >= minScore)
                merged.Add(new AgentRetrievedChunkRerankedScore(chunks[i], combinedScore));
        }

        var ranked = merged
            .OrderByDescending(x => x.Score)
            .ThenByDescending(x => x.Chunk.RrfScore)
            .ThenBy(x => x.Chunk.BestDistance)
            .ToList();

        var perArticleCount = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var results = new List<AgentRetrievedChunkRerankedScore>(maxKept);

        foreach (var item in ranked)
        {
            var count = perArticleCount.GetValueOrDefault(item.Chunk.ArticleSlug);
            if (count >= maxPerArticle)
                continue;

            perArticleCount[item.Chunk.ArticleSlug] = count + 1;
            results.Add(item);

            if (results.Count == maxKept)
                break;
        }

        logger.LogInformation(
            "Reranked {InputCount} -> {KeptCount} chunks (minScore={MinScore}) in {Elapsed}ms | Kept: [{Kept}]",
            chunks.Count,
            results.Count,
            minScore,
            sw.ElapsedMilliseconds,
            string.Join(", ", results.Select(x => $"{x.Chunk.ArticleSlug}:{x.Score}")));

        return results;
    }

    private async Task<int[]> RerankLlm(string query, List<AgentRetrievedChunk> chunks, CancellationToken ct)
    {
        var options = new ChatOptions
        {
            ModelId = "qwen3:14b",
            Temperature = 0.0f,
            MaxOutputTokens = 4,
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                ["num_ctx"] = 8192,
                ["num_gpu"] = 999,
                ["think"] = false,
                ["keep_alive"] = "10m",
            },
        };

        var scores = new int[chunks.Count];

        for (var i = 0; i < chunks.Count; i++)
        {
            var chunk = chunks[i];
            List<ChatMessage> messages =
            [
                new(ChatRole.System, BarotraumaRagAgent.RerankSingleSystemPrompt),
                new(ChatRole.User, $"Query: {query}\n\nArticle: {chunk.ArticleSlug}\nChunk:\n{chunk.Chunk}"),
            ];

            var response = await chatClient.GetResponseAsync(messages, options, ct);
            var raw = response.Text.Trim();

            if (!int.TryParse(raw, out var score))
            {
                logger.LogWarning("Unexpected rerank score '{Raw}' for chunk {ChunkArticleSlug}, defaulting to 0", raw, chunk.ArticleSlug);
                score = 0;
            }

            scores[i] = Math.Clamp(score, 0, 10);
        }

        return scores;
    }

    private static int[] RerankKeyword(string query, List<AgentRetrievedChunk> chunks)
    {
        var terms = ExtractQueryTerms(query);
        var scores = new int[chunks.Count];

        if (terms.Length == 0)
            return scores;

        for (var i = 0; i < chunks.Count; i++)
        {
            var slugLower = chunks[i].ArticleSlug.Replace('_', ' ').ToLowerInvariant();
            var textLower = chunks[i].Chunk.ToLowerInvariant();

            var slugMatches = terms.Count(t => slugLower.Contains(t));
            var textMatches = terms.Count(t => textLower.Contains(t));

            var slugScore = Math.Min(6.0, slugMatches * 4.0);
            var textScore = 4.0 * textMatches / terms.Length;

            scores[i] = Math.Clamp((int)Math.Round(slugScore + textScore), 0, 10);
        }

        return scores;
    }

    internal string? ExtractFirstWikiImageUrl(IEnumerable<AgentRetrievedChunkRerankedScore> scoredChunks)
    {
        foreach (var item in scoredChunks)
        {
            var match = Regex.Match(
                item.Chunk.Chunk,
                @"File:([^\s\)\]]+\.(?:png|jpe?g|webp|gif))",
                RegexOptions.IgnoreCase);

            if (!match.Success)
                continue;

            var fileName = match.Groups[1].Value.Replace(' ', '_');
            var hash = Convert.ToHexStringLower(MD5.HashData(System.Text.Encoding.UTF8.GetBytes(fileName)));

            var imageUrl = $"https://barotraumagame.com/baro-wiki/images/{hash[0]}/{hash[..2]}/{Uri.EscapeDataString(fileName)}";
            
            logger.LogInformation("Extracted wiki image URL: {ImageUrl}", imageUrl);

            return imageUrl;
        }

        return null;
    }
    
    private static string AugmentChunksIntoQuery(string query, List<AgentRetrievedChunkRerankedScore> scoredChunks)
    {
        var chunkContext = scoredChunks.Select((item, i) =>
            $"[Article: [{item.Chunk.ArticleSlug}]({item.Chunk.ArticleUrl}) | Relevance: {item.Score}/10]\n{item.Chunk.Chunk}");

        var context = string.Join("\n\n---\n\n", chunkContext);

        return $"Context:\n{context}\n\nQuestion: {query}";
    }

    private async Task<string> GenerateAnswer(string augmentedQuery, CancellationToken ct = default)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, BarotraumaRagAgent.GeneratorSystemPrompt),
            new(ChatRole.User, augmentedQuery),
        ];

        var options = new ChatOptions
        {
            ModelId = "qwen3:14b",
            Temperature = 0.2f,
            // MaxOutputTokens = 550,
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                ["num_ctx"] = 8192,
                ["num_gpu"] = 999,
                ["think"] = false,
                ["keep_alive"] = "10m",
            },
        };

        var sw = Stopwatch.StartNew();
        var response = await chatClient.GetResponseAsync(messages, options, ct);
        logger.LogInformation("Generated answer in {Elapsed}ms", sw.ElapsedMilliseconds);

        return response.Text.Trim();
    }

    private static readonly HashSet<string> StopWords = new(StringComparer.OrdinalIgnoreCase)
    {
        "the", "and", "for", "are", "but", "not", "you", "all", "can", "had", "her",
        "was", "one", "our", "out", "has", "how", "what", "why", "when", "who",
        "which", "with", "from", "into", "that", "this", "they", "their", "them",
        "does", "compare", "between", "about", "barotrauma",
    };

    private static string[] ExtractQueryTerms(string query) =>
        QueryTermRegex.Matches(query.ToLowerInvariant())
            .Select(m => m.Value)
            .Where(t => !StopWords.Contains(t))
            .Distinct()
            .ToArray();

    [GeneratedRegex("[a-z0-9]{3,}")]
    private static partial Regex QueryTermRegex { get; }
}