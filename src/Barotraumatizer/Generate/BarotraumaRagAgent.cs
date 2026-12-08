using System.Diagnostics;
using System.Text.Json;
using Barotraumatizer.Embed;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace Barotraumatizer.Generate;

public sealed class BarotraumaRagAgent(
    IChatClient chatClient,
    TextEmbedder embedder,
    AppDbContext db,
    ILogger<BarotraumaRagAgent> logger)
{
    public async Task<string> QueryAsync(string query, CancellationToken ct = default)
    {
        // 1. Analyze & Route
        var strategy = await AnalyzeStrategy(query, ct);

        // 2. Enhance query (always includes original query + enhanced variants/HyDE doc)
        var searchInputs = await EnhanceQuery(query, strategy, ct);

        // 3. Retrieve chunks (embed each item in searchInputs, vector search, RRF/dedupe)
        var chunks = await RetrieveChunks(searchInputs, ct);

        // 4. Rerank & Relevance gate
        // 5. Fetch parent article
        // 6. Augment
        // 7. Generate

        return "Not implemented";
    }

    internal sealed record RetrievedChunk(int Id, string ArticleSlug, string Chunk, double RrfScore, double BestDistance);
    internal async Task<IEnumerable<RetrievedChunk>> RetrieveChunks(string[] searchInputs, CancellationToken ct)
    {
        const double rrfK = 60.0;
        var sw = Stopwatch.StartNew();
        
        var embeddings = await Task.WhenAll(searchInputs.Select(q => embedder.EmbedTextAsync(q, ct)));
        var fused = new Dictionary<int, RetrievedChunk>();

        // Query sequentially because EF Core DbContext is not thread-safe
        foreach (var rawEmbedding in embeddings)
        {
            var vector = new Vector(rawEmbedding);

            var hits = await db.ArticleChunks
                .AsNoTracking()
                .OrderBy(c => c.Embedding.CosineDistance(vector))
                .Select(c => new
                {
                    c.Id,
                    c.ArticleSlug,
                    c.Chunk,
                    Distance = c.Embedding.CosineDistance(vector),
                })
                .Take(10)
                .ToListAsync(ct);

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
                    fused[hit.Id] = new RetrievedChunk(
                        hit.Id,
                        hit.ArticleSlug,
                        hit.Chunk,
                        rrfContribution,
                        hit.Distance);
                }
            }
        }

        var results = fused.Values
            .OrderByDescending(c => c.RrfScore)
            .ThenBy(c => c.BestDistance)
            .Take(20)
            .ToList();

        logger.LogInformation("Retrieved {Count} unique chunks from {QueryCount} search inputs in {Elapsed}ms", results.Count, searchInputs.Length, sw.ElapsedMilliseconds);

        return results;
    }

    internal async Task<string> AnalyzeStrategy(string query, CancellationToken ct)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, QueryAnalyzerSystemPrompt),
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

    internal async Task<string[]> EnhanceQuery(string query, string strategy, CancellationToken ct)
    {
        if (strategy == "none")
            return [query];

        List<ChatMessage> messages =
        [
            new(ChatRole.System, EnhanceSystemPrompt),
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

    private const string EnhanceSystemPrompt =
        """
        You are a query enhancement module for a Barotrauma game wiki vector RAG system.
        Given a retrieval strategy and a user query, generate search strings optimized for embedding similarity against Barotrauma wiki articles.

        Apply ONLY the requested strategy:

        - multi_query: Break down comparisons, multi-part questions, or procedural how-to/crafting/wiring tasks into 3 distinct, self-contained search queries covering each sub-topic or step (e.g., for "Compare X and Y", generate one query for X's stats/role, one for Y's stats/role, and one comparing them).
        - hyde: Write 1 concise, factual wiki-style paragraph (3-5 sentences) that directly explains the underlying Barotrauma game mechanic, cause, or progression asked about, using accurate in-game terminology (items, statuses, systems) so its embedding matches actual wiki prose.
        - expansion: Generate 3-4 broad, keyword-rich search queries covering synonyms, related item categories, variants, and sub-topics mentioned in the request so all relevant entries are retrieved.
        - step_back: Generate 2-3 queries—first 1-2 higher-level context queries about the biome, threat tier, progression stage, or general mechanic involved, followed by 1 specific query for the named submarine, item, or scenario.

        Rules:
        - Return ONLY a valid JSON array of strings, e.g. ["query 1", "query 2", "query 3"].
        - Do not wrap the output in an object, markdown code blocks, or add any explanation.
        - Keep every string focused on Barotrauma wiki terminology.
        """;

    private const string QueryAnalyzerSystemPrompt =
        """
        You are a query analyzer for a Barotrauma game wiki RAG system.
        Choose the single best retrieval enhancement strategy for the user's question:

        - none: exact factual lookup of a single item, submarine, or mechanic ("What is a PUCS?", "How much does a Dugong cost?", "How many fuel rods fit in a reactor?")
        - multi_query: comparisons, multi-part questions, or procedural how-to/crafting/wiring guides ("Compare the Azimuth and the Remora", "How do I deal with ballast flora?", "How do I wire an automatic reactor controller?")
        - hyde: analytical why/how questions about underlying game systems ("Why do reactors catch fire?", "How does husk infection progress?")
        - expansion: broad exploratory requests ("Tell me about diving suits", "What medical items exist?", "Tell me about abyssal creatures")
        - step_back: specific decision or feasibility scenarios needing broader biome, tier, or progression context first ("Should I buy the Orca 2 before entering the Aphotic Plateau?", "Is the Barsuk's hull strong enough for the Great Sea?")

        Return ONLY one of: none, multi_query, hyde, expansion, step_back. No punctuation, no explanation.
        """;
}