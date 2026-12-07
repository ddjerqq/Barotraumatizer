using System.Diagnostics;
using System.Text.Json;
using Microsoft.Extensions.AI;

namespace Barotraumatizer.Generate;

public sealed class BarotraumaRagAgent(IChatClient chatClient, ILogger<BarotraumaRagAgent> logger)
{
    public async Task<string> AskAsync(string query, CancellationToken ct = default)
    {
        // 1. Analyze & Route
        var (queryClassification, enhancementStrategy) = await AnalyzeAndRoute(query, ct);

        // 2. Enhance query
        // 3. Retrieve chunks
        // 4. Rerank & Relevance gate
        // 5. Fetch parent article
        // 6. Augment
        // 7. Generate

        return "Not implemented";
    }

    public async Task<(string queryClassification, string enhancementStrategy)> AnalyzeAndRoute(string query, CancellationToken ct)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, QueryAnalyzerSystemPrompt),
            new(ChatRole.User, $"{query}"),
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
        logger.LogInformation("Analyzed {Query} and determined: {Answer} in {elapsed}ms", query, response.Text, sw.ElapsedMilliseconds);

        var dict = JsonSerializer.Deserialize<Dictionary<string, string>>(response.Text) ?? throw new InvalidOperationException($"Unexpected response format: {response.Text}");
        return (dict["search_mode"], dict["strategy"]);
    }

    private const string QueryAnalyzerSystemPrompt =
        """
        You are a query analyzer for a Barotrauma game wiki RAG system backed by PostgreSQL.
        Database schema:
        - `articles` (slug, categories text[], metadata jsonb): structured wiki infobox stats (e.g., tier, price, class, cargo_capacity, hardpoints, item stats/tags).
        - `article_chunks` (chunk, embedding): vector-indexed wiki article prose (mechanics, lore, guides, single-object details).

        Analyze the user's question and return a JSON object with these two fields:

        - "search_mode": "rag" | "sql" | "both"
          - Use "sql" ONLY when the question clearly requires sorting, counting, or filtering across multiple `articles` using `categories` or `metadata` infobox fields (e.g., "cheapest Tier 2 sub", "List Tier 3 attack subs by cargo capacity", "turrets using depleted fuel"). Do NOT use "sql" for single-object mechanics or prose facts (like reactor fuel rod capacity or item effects).
          - Use "rag" for mechanics, lore, crafting/wiring guides, medical treatment, or how-to questions.
          - Use "both" if the question needs both `articles` metadata filtering/stats AND `article_chunks` prose (e.g., comparisons, recommendations, biome feasibility), or if you are at all unsure—NEVER guess "sql" alone when in doubt.

        - "strategy": "none" | "multi_query" | "hyde" | "expansion" | "step_back"
          - "none": exact factual lookup of a single item, sub, or mechanic ("What is a PUCS?", "How much does a Dugong cost?", "How many fuel rods fit in a reactor?")
          - "multi_query": multi-hop comparisons, multi-part questions, or procedural how-to/crafting/wiring guides ("How good is the Humpback vs Typhon?", "How do I deal with ballast flora?", "How do I wire an automatic reactor controller?")
          - "hyde": analytical why/how questions about underlying game systems ("Why do reactors catch fire?", "How does husk infection progress?")
          - "expansion": broad exploratory requests ("Tell me about diving suits", "What medical items exist?")
          - "step_back": specific decision or feasibility scenarios ("Should I buy X before Y?", "Is X strong enough for biome Y?") needing broader biome or progression context first.

        Return ONLY valid JSON. No markdown, no explanation.
        """;
}