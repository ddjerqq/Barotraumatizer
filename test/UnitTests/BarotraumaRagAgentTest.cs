using System.Text.Json;
using System.Text.Json.Serialization;
using Barotraumatizer;
using Barotraumatizer.Embed;
using Barotraumatizer.Generate;
using Barotraumatizer.Store;
using Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace UnitTests;

[TestFixture]
[Explicit("requires ollama")]
public class BarotraumaRagAgentTest
{
    private IChatClient _chatClient;
    private BarotraumaRagAgent _agent;

    [SetUp]
    public void SetUp()
    {
        _chatClient = new OllamaApiClient(new Uri("http://localhost:11434"));

        var embedder = new TextEmbedder((OllamaApiClient)_chatClient, new NUnitLogger<TextEmbedder>());

        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("PG__CONNECTION_STRING") ?? throw new InvalidOperationException("PG__CONNECTION_STRING is not set"), opt => opt.UseVector())
            .Options);

        _agent = new BarotraumaRagAgent(_chatClient, embedder, db, new NUnitLogger<BarotraumaRagAgent>());
    }

    [TearDown]
    public void Teardown()
    {
        _chatClient.Dispose();
    }

    [Test]
    [TestCase("What is the price of a Camel?", "none")]
    [TestCase("List all Tier 3 attack submarines sorted by cargo capacity.", "multi_query")]
    [TestCase("How do I cure husk infection before it becomes fatal?", "hyde")]
    [TestCase("What is an Abyssal Diving Suit?", "none")]
    [TestCase("Tell me about the different types of alien artifacts.", "expansion")]
    [TestCase("Compare the Azimuth and the Remora.", "multi_query")]
    [TestCase("How do I wire an automatic reactor controller using components?", "multi_query")]
    [TestCase("How many fuel rod slots does the nuclear reactor have exactly?", "none")]
    [TestCase("Which medical items treat internal damage; and how do I craft the most effective one?", "multi_query")]
    [TestCase("Is the Barsuk's hull strong enough for the Great Sea?", "step_back")]
    [TestCase("What are the best weapons to buy for a security officer early in a campaign?", "multi_query")]
    [TestCase("Which Tier 1 submarines do NOT have a fabricator?", "multi_query")]
    [TestCase("What's the deal with depleted fuel?", "hyde")]
    [TestCase("Why do Separatist missions pay differently than Coalition ones; and which faction sells the cheaper diving suits?", "multi_query")]
    [TestCase("Which Tier 2 transport submarine has the largest cargo capacity?", "none")]
    [TestCase("List all turret weapons that use alien blood or fulgurium.", "multi_query")]
    [TestCase("How many hardpoints does the Kastrull have?", "none")]
    [TestCase("What is the crush depth of a standard Diving Suit?", "none")]
    [TestCase("What does Calyxanide do?", "none")]
    [TestCase("How do I craft Volatile Fulgurium Fuel Rods?", "multi_query")]
    [TestCase("How do I set up a water detector to automatically trigger bilge pumps?", "multi_query")]
    [TestCase("Why does pressure kill crewmates even when they are wearing a diving mask?", "hyde")]
    [TestCase("How does Morbusine poisoning progress if left untreated?", "hyde")]
    [TestCase("Tell me about the different types of abyssal creatures.", "expansion")]
    [TestCase("What mechanic talents exist for submarine repairs and crafting?", "expansion")]
    [TestCase("Compare the Railgun and the Flak Cannon for fighting Endworms.", "multi_query")]
    [TestCase("Should I upgrade from the Typhon to the Winterhalter before entering the Hydrothermal Wastes?", "step_back")]
    [TestCase("What are the most cost-effective turret upgrades for a mid-game submarine?", "multi_query")]
    public async Task Test_ClassificationAndStrategy_AreCorrect(string query, string expectedEnhancement)
    {
        var ct = TestContext.CurrentContext.CancellationToken;
        var actualEnhancement = await _agent.AnalyzeStrategy(query, ct);

        await TestContext.Out.WriteLineAsync($"[{query}] enhancement: {actualEnhancement}", ct);
        Assert.That(actualEnhancement, Is.EqualTo(expectedEnhancement));
    }

    [Test]
    [TestCase("What is a PUCS?", "none", 1, 1)]
    [TestCase("Compare the Azimuth and the Remora.", "multi_query", 3, 5)]
    [TestCase("How do I wire an automatic reactor controller using components?", "multi_query", 3, 5)]
    [TestCase("How does husk infection progress?", "hyde", 2, 2)]
    [TestCase("Why do reactors catch fire?", "hyde", 2, 2)]
    [TestCase("Tell me about diving suits", "expansion", 3, 6)]
    [TestCase("What medical items exist?", "expansion", 3, 6)]
    [TestCase("Should I upgrade from the Typhon to the Winterhalter before entering the Hydrothermal Wastes?", "step_back", 3, 5)]
    [TestCase("Is the Barsuk's hull strong enough for the Great Sea?", "step_back", 3, 5)]
    public async Task Test_EnhanceQuery_ReturnsValidQueries(string query, string strategy, int minCount, int maxCount)
    {
        var ct = TestContext.CurrentContext.CancellationToken;
        var result = await _agent.EnhanceQuery(query, strategy, ct);

        foreach (var item in result)
            await TestContext.Out.WriteLineAsync($"[{strategy}] {item}", ct);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(result, Has.Length.InRange(minCount, maxCount));
            Assert.That(result[0], Is.EqualTo(query));
            Assert.That(result, Is.All.Not.Null.And.Not.Empty);

            if (strategy == "hyde")
                Assert.That(result[1], Has.Length.GreaterThan(80));
        }
    }


    [Test]
    public async Task Test_CorrectChunksAreFetched()
    {
        var chunks = await _agent.RetrieveChunks(["What is a PUCS?"]);
        await TestContext.Out.WriteLineAsync(string.Join("\n\n=========================================\n\n",
            chunks.Select(c => $"slug: {c.ArticleSlug} dist: {c.BestDistance:F2} RRF: {c.RrfScore:F2}\nContent:\n{c.Chunk}")));
    }

    [Test]
    public async Task Test_ChunkReranking_IsCorrect()
    {
        var query = "What is a PUCS?";
        var chunks = await _agent.RetrieveChunks([query]);
        var scoredChunks = await _agent.RerankChunks(query, chunks.ToList());

        foreach (var chunk in scoredChunks)
        {
            await TestContext.Out.WriteLineAsync($"slug: {chunk.Chunk.ArticleSlug} dist: {chunk.Chunk.BestDistance:F2} RRF: {chunk.Chunk.RrfScore:F2} relevance: {chunk.Score:F2}\nContent:\n{chunk.Chunk}");
        }
    }

    [Test]
    [TestCaseSource(nameof(GetRagTestCases))]
    public async Task Test_BarotraumaRagAgent_E2E((string, string) pair)
    {
        var (query, expectedAnswer) = pair;

        var actualAnswer = "";
        await foreach (var step in _agent.QueryAsync(query))
        {
            if (!step.IsFinal) continue;
            actualAnswer = step.Text;
        }

        await TestContext.Out.WriteLineAsync($"Question: {query}\nAnswer:\n{actualAnswer}");

        var eval = await EvaluateAnswerAsync(
            _chatClient,
            query,
            expectedAnswer,
            actualAnswer);

        await TestContext.Out.WriteLineAsync(
            $"""
             === QUESTION: {query} ===
             EXPECTED: {expectedAnswer}
             ACTUAL: {actualAnswer}
             SCORES: Accuracy={eval.Accuracy}/10, Relevance={eval.Relevance}/10, Quality={eval.Quality}/10
             REASON: {eval.Reason}
             """);

        Assert.Multiple(() =>
        {
            Assert.That(eval.Accuracy, Is.GreaterThanOrEqualTo(7), $"Accuracy {eval.Accuracy}/10 (< 8). Reason: {eval.Reason}\nActual: {actualAnswer}");
            Assert.That(eval.Relevance, Is.GreaterThanOrEqualTo(7), $"Relevance {eval.Relevance}/10 (< 8). Reason: {eval.Reason}\nActual: {actualAnswer}");
            Assert.That(eval.Quality, Is.GreaterThanOrEqualTo(7), $"Quality {eval.Quality}/10 (< 8). Reason: {eval.Reason}\nActual: {actualAnswer}");
        });
    }

    private static async Task<RagEvalResult> EvaluateAnswerAsync(
        IChatClient chatClient,
        string question,
        string expectedAnswer,
        string actualAnswer)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, JudgeSystemPrompt),
            new(ChatRole.User,
                $"""
                 Question: {question}

                 Reference Answer:
                 {expectedAnswer}

                 Actual RAG Answer:
                 {actualAnswer}
                 """),
        ];

        var options = new ChatOptions
        {
            ModelId = "LLM__MODEL".FromEnvRequired(),
            Temperature = 0.0f,
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                ["num_ctx"] = 8192,
                ["num_gpu"] = 999,
                ["think"] = false,
                ["keep_alive"] = "10m",
            },
        };

        var response = await chatClient.GetResponseAsync(messages, options);
        return JsonSerializer.Deserialize<RagEvalResult>(response.Text) ?? throw new InvalidOperationException($"Unexpected judge output: {response.Text}");
    }

    private const string JudgeSystemPrompt =
        """
        You are an automated evaluator for a RAG system. You do NOT have external knowledge of the game; evaluate ONLY using the text provided below.

        Compare the Actual RAG Answer against the Reference Answer:
        - accuracy (0-10): Are the facts from the Reference Answer present in the Actual RAG Answer without being contradicted? Ignore any extra items, stats, or details not in the Reference Answer—do NOT judge whether they are true or false.
        - relevance (0-10): Does the Actual RAG Answer directly answer the Question asked?
        - quality (0-10): Is the Actual RAG Answer clear, well-structured, and free of hedging/missing-info disclaimers?

        Rules:
        - NEVER claim an extra item or number in the Actual RAG Answer is "incorrect" unless it directly contradicts a fact in the Reference Answer.
        - Return ONLY valid JSON:
          {"accuracy": 9, "relevance": 9, "quality": 8, "reason": "short one-sentence explanation"}
        - Do not wrap in markdown code blocks or add any extra text.
        """;

    private static IEnumerable<(string query, string answer)> GetRagTestCases()
    {
        var testData = new Dictionary<string, string>
        {
            // Strategy: none (6) — exact factual lookups
            ["What is a PUCS?"] =
                "The PUCS (Personal Underwater Containment Suit) is an Engineer-crafted diving suit that does not consume oxygen from its tank in breathable air, provides radiation protection/immunity, includes an auto-injector slot, and protects against high water pressure.",
            ["How many fuel rods fit in a nuclear reactor?"] =
                "A submarine nuclear reactor has 4 fuel rod slots.",
            ["What cures Morbusine poisoning?"] =
                "Morbusine poisoning is cured with Morbusine Antidote.",
            ["What tool is used to repair electrical junction boxes?"] =
                "A Screwdriver is used to repair electrical junction boxes (and other electrical devices).",
            ["What item is used to cure radiation sickness?"] =
                "Antirad cures radiation sickness.",
            ["What does Naloxone treat?"] =
                "Naloxone treats opiate overdose and opiate addiction (withdrawal) caused by Morphine or Fentanyl.",

            // Strategy: multi_query (6) — comparisons & procedural how-tos
            ["How do I deal with ballast flora?"] =
                "Drain the infected ballast tank and cut power to or disable its pump so the flora is not submerged, then destroy it using a welding tool, plasma cutter, or flamer/incendiary weapon while wearing a diving suit or mask.",
            ["Compare the Dugong and the Humpback submarines."] =
                "The Dugong is a smaller Tier 1 Scout submarine with no onboard fabricator or deconstructor, whereas the Humpback is a larger Tier 1 Attack submarine equipped with a fabricator, deconstructor, and heavier weaponry (including a railgun/large hardpoint).",
            ["How do I craft an Oxygen Tank and refill it?"] =
                "An Oxygen Tank can be crafted in a Fabricator (using Aluminium) and refilled by placing it inside an Oxygen Generator or Oxygen Tank Shelf.",
            ["Compare Morphine and Fentanyl for treating injuries."] =
                "Fentanyl is stronger and heals more internal damage/burn faster than Morphine, but it also carries a higher risk of opiate overdose and addiction.",
            ["How do I safely transport an Alien Artifact?"] =
                "Place the Alien Artifact inside an Artifact Containment Case (or crate/containment unit) to suppress its harmful effects such as fire, EMP, flooding, or psychosis.",
            ["Compare the Coilgun and the Railgun."] =
                "The Coilgun is a rapid-fire small turret effective against swarms and medium creatures using ammunition boxes, while the Railgun is a slow-firing large turret that shoots heavy shells (and nuclear/canister shells) for high burst damage against large targets.",

            // Strategy: hyde (6) — analytical why/how mechanics
            ["Why do nuclear reactors catch fire?"] =
                "Reactors catch fire when their temperature overheats—commonly caused by inserting too many fuel rods, sudden drops in power load without lowering fission rate, or low reactor condition from lack of repair.",
            ["How does husk infection progress?"] =
                "Husk infection progresses in stages after a husk bite or Husk Egg injection: early stages cause mild symptoms, later stages remove the ability to speak while granting underwater breathing/pressure resistance, and at 100% it kills/turns the host into a Husk unless cured with Calyxanide or broad-spectrum antibiotics.",
            ["Why does active sonar attract monsters?"] =
                "Active sonar emits loud sound pings into the water that nearby hostile creatures can detect from a long distance, drawing them toward the submarine, whereas passive sonar listens without emitting noise.",
            ["How does water pressure affect crew without a diving suit?"] =
                "When a room floods at depths exceeding a human's crush depth (or outside the submarine), high water pressure causes rapid barotrauma, crushing and killing unprotected crew members.",
            ["Why do junction boxes catch fire or break during power spikes?"] =
                "When the reactor outputs significantly more power than the submarine's current load, the resulting overvoltage damages electrical junction boxes and can ignite fires.",
            ["How does psychosis affect a crew member?"] =
                "Psychosis causes hallucinations—such as fake fires, fake hull leaks/flooding, phantom monsters, and distorted audio—and can be treated with Haloperidol or by reducing stress/causes.",

            // Strategy: expansion (6) — broad exploratory
            ["What diving suits exist in Barotrauma?"] =
                "Diving suits include the standard Diving Suit, Combat Diving Suit, Abyss Diving Suit, PUCS, Exosuit, and Slipsuit (plus Respawn Suit).",
            ["What medical items treat bleeding?"] =
                "Bleeding is treated with Bandages, Plastiseal, and Antibiotic Glue (with Saline, Blood Packs, or Alien Blood used to restore lost blood).",
            ["What abyssal creatures can spawn in the Abyss?"] =
                "The three abyssal creatures are the Endworm, Charybdis, and Latcher.",
            ["What poisons exist in Barotrauma?"] =
                "Common poisons include Morbusine, Cyanide, Sufforin, Radiotoxin, Deliriumine, and Paralysis/Paralyzant (plus Husk Eggs/Calyx extract).",
            ["What ores and minerals can be mined in caves?"] =
                "Minable ores and minerals include Copper, Iron, Quartz, Titanium-Aluminium/Titanite, Uranium, Thorium, Pyromorphite, Amblygonite, Hydroxyapatite, and Galena.",
            ["What crew jobs are playable in Barotrauma?"] =
                "The six playable jobs are Captain, Security Officer, Medical Doctor, Electrical Engineer, Mechanic, and Assistant.",

            // Strategy: step_back (6) — progression / biome / tier decisions
            ["Is the Barsuk's hull strong enough for the Great Sea?"] =
                "No. The Barsuk is a Tier 1 Attack submarine with a lower hull upgrade cap and crush depth, while the Great Sea is a deep late-game biome that requires higher-tier submarines (or heavy Mechanic retrofit upgrades) to survive the pressure and threats.",
            ["Should I upgrade from a Tier 1 submarine before entering the Aphotic Plateau?"] =
                "Yes. The Aphotic Plateau is a mid-to-late-game biome with greater depths and stronger creatures, so upgrading to a Tier 2 or Tier 3 submarine gives higher hull upgrade caps, deeper crush depth, and better firepower/fabrication.",
            ["Is a standard Diving Suit enough for exploring the Abyss?"] =
                "No. A standard Diving Suit has a crush depth of around 4,000 meters, which is insufficient for the Abyss; you need an Abyss Diving Suit, PUCS, or Exosuit to survive abyssal water pressure.",
            ["Should I use Thorium fuel rods instead of Uranium fuel rods in an early-game reactor?"] =
                "Thorium fuel rods last longer and produce more heat/power output, but they deplete slower and can overheat a weak or un-upgraded reactor if automatic control or manual monitoring isn't careful.",
            ["Is the Azimuth a good choice for a large crew of 10 players?"] =
                "No. The Azimuth is a fast, compact Scout submarine designed for a small crew (around 3–5); a 10-player crew is better suited to a larger Tier 2/Tier 3 submarine like the Remora, Berilia, Typhon 2, or Kastrull.",
            ["Can you rely solely on Bot AI to cure Husk infection and internal bleeding?"] =
                "Bots set to treat crew can apply basic bandages and medicine if stocked, but they can run out of specialized antidotes like Calyxanide or misuse opiates, so human oversight and proper medical stocking are important."
        };

        foreach (var pair in testData)
        {
            yield return (pair.Key, pair.Value);
        }
    }
}

public sealed record RagEvalResult(
    [property: JsonPropertyName("accuracy")]
    int Accuracy,
    [property: JsonPropertyName("relevance")]
    int Relevance,
    [property: JsonPropertyName("quality")]
    int Quality,
    [property: JsonPropertyName("reason")] string Reason);