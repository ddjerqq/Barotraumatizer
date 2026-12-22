using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using Barotraumatizer.Embed;
using Barotraumatizer.Store;
using Barotraumatizer.Telemetry;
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
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    public async IAsyncEnumerable<GenerationStep> QueryAsync(
        string query,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        using var root = StartSpan("barotrauma-rag-query", "agent", input: query);
        root?.SetTag("langfuse.trace.name", "barotrauma-rag-query");
        root?.SetTag("langfuse.trace.tags", new[] { "rag", "barotrauma" });

        var sw = Stopwatch.StartNew();

        yield return new GenerationStep($"Start processing query: '{query}'", sw.Elapsed, false);

        // 1. Analyze & Route
        Activity.Current = root;
        var strategy = await AnalyzeStrategy(query, ct);
        root?.SetTag("langfuse.trace.metadata.strategy", strategy);
        yield return new GenerationStep($"Analyzed strategy for query enhancement. Selected strategy: {strategy}", sw.Elapsed, false);

        // 2. Enhance query (always includes original query + enhanced variants/HyDE doc)
        Activity.Current = root;
        var searchInputs = await EnhanceQuery(query, strategy, ct);
        yield return new GenerationStep($"Enhanced query into {searchInputs.Length} search inputs.", sw.Elapsed, false);

        // 3. Retrieve chunks (embed each item in searchInputs, vector search, RRF/dedupe)
        Activity.Current = root;
        var chunks = await RetrieveChunks(searchInputs, ct);
        yield return new GenerationStep($"Retrieved {chunks.Count} chunks.", sw.Elapsed, false);

        // 4. Rerank & Relevance gate
        Activity.Current = root;
        var scoredChunks = await RerankChunks(query, chunks, ct);
        yield return new GenerationStep($"Reranked chunks. Selected {scoredChunks.Count} most relevant chunks.", sw.Elapsed, false);

        // 4.1 Extract image from the chunks, if it exists
        Activity.Current = root;
        var wikiImage = ExtractFirstWikiImageUrl(scoredChunks);
        if (wikiImage is not null)
        {
            root?.SetTag("langfuse.observation.metadata.wiki_image", wikiImage);
            yield return new GenerationStep(wikiImage, sw.Elapsed, false, true);
        }

        if (chunks.Count == 0)
        {
            const string emptyMsg = "No relevant chunks found for the query. Unable to generate an answer.";
            Activity.Current = root;
            root?.SetTag("langfuse.observation.output", emptyMsg);
            root?.SetTag("langfuse.observation.level", "WARNING");
            yield return new GenerationStep(emptyMsg, sw.Elapsed, true);
            yield break;
        }

        // 5. Augment
        var augmentedPrompt = AugmentChunksIntoQuery(query, scoredChunks);
        yield return new GenerationStep("Augmented query with context from retrieved chunks.\nGenerating answer.", sw.Elapsed, false);

        // 6. Generate
        Activity.Current = root;
        var answer = await GenerateAnswer(augmentedPrompt, ct);
        root?.SetTag("langfuse.observation.output", answer);
        root?.SetTag("langfuse.observation.metadata.total_ms", sw.ElapsedMilliseconds.ToString());
        root?.SetTag("langfuse.observation.metadata.retrieved_count", chunks.Count.ToString());
        root?.SetTag("langfuse.observation.metadata.kept_count", scoredChunks.Count.ToString());

        logger.LogInformation("Query '{Query}' completed in {Elapsed}ms", query, sw.ElapsedMilliseconds);
        yield return new GenerationStep(answer, sw.Elapsed, true);
    }

    internal async Task<string> AnalyzeStrategy(string query, CancellationToken ct = default)
    {
        using var span = StartSpan("analyze-strategy", "chain", input: query);

        List<ChatMessage> messages =
        [
            new(ChatRole.System, BarotraumaRagAgent.QueryAnalyzerSystemPrompt),
            new(ChatRole.User, query),
        ];

        var options = CreateChatOptions(temperature: 0.0f);

        var response = await chatClient.GetResponseAsync(messages, options, ct);
        var rawStrategy = response.Text.Trim().Trim('"').ToLowerInvariant();

        HashSet<string> validStrategies = ["none", "multi_query", "hyde", "expansion", "step_back"];
        var finalStrategy = validStrategies.Contains(rawStrategy) ? rawStrategy : "none";

        if (finalStrategy != rawStrategy)
        {
            span?.SetTag("langfuse.observation.level", "WARNING");
            span?.SetTag("langfuse.observation.status_message", $"Unexpected strategy '{rawStrategy}', falling back to 'none'");
            logger.LogWarning("Unexpected strategy '{Strategy}' for query '{Query}', falling back to 'none'", rawStrategy, query);
        }

        span?.SetTag("langfuse.observation.output", finalStrategy);
        span?.SetTag("langfuse.observation.metadata.raw_strategy", rawStrategy);
        return finalStrategy;
    }

    internal async Task<string[]> EnhanceQuery(string query, string strategy, CancellationToken ct = default)
    {
        using var span = StartSpan("enhance-query", "chain", input: new { query, strategy });

        if (strategy == "none")
        {
            span?.SetTag("langfuse.observation.output", JsonSerializer.Serialize(new[] { query }, JsonOpts));
            span?.SetTag("langfuse.observation.metadata.skipped", "true");
            return [query];
        }

        List<ChatMessage> messages =
        [
            new(ChatRole.System, BarotraumaRagAgent.EnhanceSystemPrompt),
            new(ChatRole.User, $"Strategy: {strategy}\nQuery: {query}"),
        ];

        var options = CreateChatOptions(temperature: 0.2f);
        var response = await chatClient.GetResponseAsync(messages, options, ct);

        var enhanced = JsonSerializer.Deserialize<string[]>(response.Text)
            ?? throw new InvalidOperationException($"Unexpected response format: {response.Text}");

        string[] result = [query, .. enhanced];
        span?.SetTag("langfuse.observation.output", JsonSerializer.Serialize(result, JsonOpts));
        span?.SetTag("langfuse.observation.metadata.variant_count", result.Length.ToString());
        return result;
    }

    internal async Task<List<AgentRetrievedChunk>> RetrieveChunks(string[] searchInputs, CancellationToken ct = default)
    {
        const double rrfK = 60.0;
        using var span = StartSpan("retrieve-chunks", "retriever", input: searchInputs);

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

        span?.SetTag("langfuse.observation.metadata.vector_lists", vectorHitLists.Count.ToString());
        span?.SetTag("langfuse.observation.metadata.keyword_hits", keywordHits.Count.ToString());
        span?.SetTag("langfuse.observation.metadata.fused_total", fused.Count.ToString());
        span?.SetTag("langfuse.observation.metadata.returned_count", results.Count.ToString());

        span?.SetTag("langfuse.observation.output", JsonSerializer.Serialize(
            results.Select(c => new
            {
                slug = c.ArticleSlug,
                url = c.ArticleUrl,
                rrf = Math.Round(c.RrfScore, 5),
                distance = Math.Round(c.BestDistance, 5),
                preview = c.Chunk.Length > 200 ? c.Chunk[..200] + "..." : c.Chunk
            }), JsonOpts));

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
        using var span = StartSpan("retrieve-vector", "retriever", input: searchInputs);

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

        span?.SetTag("langfuse.observation.output", JsonSerializer.Serialize(
            allHits.Select((list, idx) => new
            {
                query = searchInputs[idx],
                count = list.Count,
                top = list.Select(h => new { h.ArticleSlug, distance = Math.Round(h.Distance, 4) })
            }), JsonOpts));

        return allHits;
    }

    private async Task<List<ChunkSearchHit>> RetrieveChunksKeyword(string query, CancellationToken ct)
    {
        var terms = ExtractQueryTerms(query);
        using var span = StartSpan("retrieve-keyword", "retriever", input: new { query, terms });

        if (terms.Length == 0)
        {
            span?.SetTag("langfuse.observation.output", "[]");
            return [];
        }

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

        span?.SetTag("langfuse.observation.output", JsonSerializer.Serialize(
            hits.Select(h => new { h.ArticleSlug, rank = Math.Round(h.Rank, 4) }), JsonOpts));

        return hits
            .Select(h => new ChunkSearchHit(h.Id, h.ArticleSlug, h.Url, h.Chunk, 1.0))
            .ToList();
    }

    internal async Task<List<AgentRetrievedChunkRerankedScore>> RerankChunks(
        string query,
        List<AgentRetrievedChunk> chunks,
        CancellationToken ct = default)
    {
        const int minScore = 5;
        const int maxKept = 8;
        const int maxPerArticle = 2;

        using var span = StartSpan("rerank-chunks", "evaluator", input: new
        {
            query,
            inputCount = chunks.Count,
            minScore,
            maxKept,
            maxPerArticle
        });

        if (chunks.Count == 0)
        {
            span?.SetTag("langfuse.observation.output", "[]");
            return [];
        }

        var llmScores = await RerankLlm(query, chunks, ct);
        var keywordScores = RerankKeyword(query, chunks);

        var scoreAudit = new List<object>(chunks.Count);
        var merged = new List<AgentRetrievedChunkRerankedScore>(chunks.Count);

        for (var i = 0; i < chunks.Count; i++)
        {
            var combinedScore = Math.Clamp((int)Math.Round(llmScores[i] * 0.8 + keywordScores[i] * 0.2), 0, 10);
            var passed = combinedScore >= minScore;

            scoreAudit.Add(new
            {
                slug = chunks[i].ArticleSlug,
                llm = llmScores[i],
                keyword = keywordScores[i],
                combined = combinedScore,
                rrf = Math.Round(chunks[i].RrfScore, 5),
                distance = Math.Round(chunks[i].BestDistance, 5),
                passedThreshold = passed
            });

            if (passed)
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

        span?.SetTag("langfuse.observation.metadata.input_count", chunks.Count.ToString());
        span?.SetTag("langfuse.observation.metadata.kept_count", results.Count.ToString());
        span?.SetTag("langfuse.observation.output", JsonSerializer.Serialize(new
        {
            kept = results.Select(x => new { slug = x.Chunk.ArticleSlug, score = x.Score }),
            allScored = scoreAudit
        }, JsonOpts));

        return results;
    }

    private async Task<int[]> RerankLlm(string query, List<AgentRetrievedChunk> chunks, CancellationToken ct)
    {
        using var span = StartSpan("rerank-llm", "chain", input: new { query, chunkCount = chunks.Count });

        var options = CreateChatOptions(temperature: 0.0f, maxOutputTokens: 4);
        var scores = new int[chunks.Count];
        var invalidCount = 0;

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
                invalidCount++;
                logger.LogWarning("Unexpected rerank score '{Raw}' for chunk {ChunkArticleSlug}, defaulting to 0", raw, chunk.ArticleSlug);
                score = 0;
            }

            scores[i] = Math.Clamp(score, 0, 10);
        }

        if (invalidCount > 0)
        {
            span?.SetTag("langfuse.observation.level", "WARNING");
            span?.SetTag("langfuse.observation.status_message", $"{invalidCount} chunk(s) returned non-integer scores");
        }

        span?.SetTag("langfuse.observation.output", JsonSerializer.Serialize(
            chunks.Select((c, i) => new { slug = c.ArticleSlug, llmScore = scores[i] }), JsonOpts));

        return scores;
    }

    private static int[] RerankKeyword(string query, List<AgentRetrievedChunk> chunks)
    {
        var terms = ExtractQueryTerms(query);
        using var span = StartSpan("rerank-keyword", "evaluator", input: new { query, terms });

        var scores = new int[chunks.Count];

        if (terms.Length == 0)
        {
            span?.SetTag("langfuse.observation.output", "[]");
            return scores;
        }

        for (var i = 0; i < chunks.Count; i++)
        {
            var slugLower = chunks[i].ArticleSlug.Replace('_', ' ').ToLowerInvariant();
            var textLower = chunks[i].Chunk.ToLowerInvariant();

            var slugMatches = terms.Count(slugLower.Contains);
            var textMatches = terms.Count(textLower.Contains);

            var slugScore = Math.Min(6.0, slugMatches * 4.0);
            var textScore = 4.0 * textMatches / terms.Length;

            scores[i] = Math.Clamp((int)Math.Round(slugScore + textScore), 0, 10);
        }

        span?.SetTag("langfuse.observation.output", JsonSerializer.Serialize(
            chunks.Select((c, i) => new { slug = c.ArticleSlug, keywordScore = scores[i] }), JsonOpts));

        return scores;
    }

    internal string? ExtractFirstWikiImageUrl(IEnumerable<AgentRetrievedChunkRerankedScore> scoredChunks)
    {
        using var span = StartSpan("extract-wiki-image", "span");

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

            span?.SetTag("langfuse.observation.output", imageUrl);
            span?.SetTag("langfuse.observation.metadata.source_slug", item.Chunk.ArticleSlug);
            return imageUrl;
        }

        span?.SetTag("langfuse.observation.output", "null");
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
        using var span = StartSpan("generate-answer", "chain", input: augmentedQuery);

        List<ChatMessage> messages =
        [
            new(ChatRole.System, BarotraumaRagAgent.GeneratorSystemPrompt),
            new(ChatRole.User, augmentedQuery),
        ];

        var options = CreateChatOptions(temperature: 0.2f);
        var response = await chatClient.GetResponseAsync(messages, options, ct);
        var answer = response.Text.Trim();

        span?.SetTag("langfuse.observation.output", answer);
        return answer;
    }

    private static Activity? StartSpan(string name, string observationType, object? input = null)
    {
        var activity = BarotraumatizerTelemetry.Source.StartActivity(name);
        if (activity is null) return null;

        activity.SetTag("langfuse.observation.type", observationType);
        if (input is not null)
        {
            activity.SetTag(
                "langfuse.observation.input",
                input is string s ? s : JsonSerializer.Serialize(input, JsonOpts));
        }

        return activity;
    }

    private static ChatOptions CreateChatOptions(float temperature, int? maxOutputTokens = null) => new()
    {
        ModelId = "LLM__MODEL".FromEnvRequired(),
        Temperature = temperature,
        MaxOutputTokens = maxOutputTokens,
        AdditionalProperties = new AdditionalPropertiesDictionary
        {
            ["num_ctx"] = 8192,
            ["num_gpu"] = 999,
            ["think"] = false,
            ["keep_alive"] = "10m",
        },
    };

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