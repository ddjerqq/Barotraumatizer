using Barotraumatizer.Embed;
using Barotraumatizer.Generate;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using OllamaSharp;

namespace UnitTests;

[TestFixture]
[Explicit("requires ollama")]
public class BarotraumaRagAgentTest
{
    private BarotraumaRagAgent _agent;

    [SetUp]
    public void SetUp()
    {
        var ollamaApiClient = new OllamaApiClient(new Uri("http://localhost:11434"));
        var embedder = new TextEmbedder(ollamaApiClient, new NullLogger<TextEmbedder>());

        var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseNpgsql(Environment.GetEnvironmentVariable("PG__CONNECTION_STRING") ?? throw new InvalidOperationException("PG__CONNECTION_STRING is not set"))
            .Options);
        
        // TODO figure out for the db here
        _agent = new BarotraumaRagAgent(ollamaApiClient, embedder, db, new NullLogger<BarotraumaRagAgent>());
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
}