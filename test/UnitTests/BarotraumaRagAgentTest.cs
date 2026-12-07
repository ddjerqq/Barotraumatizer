using Barotraumatizer.Generate;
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
        var logger = new NullLogger<BarotraumaRagAgent>();
        _agent = new BarotraumaRagAgent(ollamaApiClient, logger);
    }

    [Test]
    [TestCase("What is the price of a Camel?", "sql", "none")]
    [TestCase("List all Tier 3 attack submarines sorted by cargo capacity.", "sql", "none")]
    [TestCase("How do I cure husk infection before it becomes fatal?", "rag", "hyde")]
    [TestCase("What is an Abyssal Diving Suit?", "rag", "none")]
    [TestCase("Tell me about the different types of alien artifacts.", "rag", "expansion")]
    [TestCase("Compare the Azimuth and the Remora.", "rag", "multi_query")]
    [TestCase("How do I wire an automatic reactor controller using components?", "rag", "multi_query")]
    [TestCase("How many fuel rod slots does the nuclear reactor have exactly?", "sql", "none")]
    [TestCase("Which medical items treat internal damage; and how do I craft the most effective one?", "both", "multi_query")]
    [TestCase("Is the Barsuk's hull strong enough for the Great Sea?", "both", "step_back")]
    [TestCase("What are the best weapons to buy for a security officer early in a campaign?", "both", "expansion")]
    [TestCase("Which Tier 1 submarines do NOT have a fabricator?", "sql", "none")]
    [TestCase("What's the deal with depleted fuel?", "rag", "hyde")]
    [TestCase("Why do Separatist missions pay differently than Coalition ones; and which faction sells the cheaper diving suits?", "both", "multi_query")]
    [TestCase("Which Tier 2 transport submarine has the largest cargo capacity?", "sql", "none")]
    [TestCase("List all turret weapons that use alien blood or fulgurium.", "sql", "none")]
    [TestCase("How many hardpoints does the Kastrull have?", "sql", "none")]
    [TestCase("What is the crush depth of a standard Diving Suit?", "rag", "none")]
    [TestCase("What does Calyxanide do?", "rag", "none")]
    [TestCase("How do I craft Volatile Fulgurium Fuel Rods?", "rag", "multi_query")]
    [TestCase("How do I set up a water detector to automatically trigger bilge pumps?", "rag", "multi_query")]
    [TestCase("Why does pressure kill crewmates even when they are wearing a diving mask?", "rag", "hyde")]
    [TestCase("How does Morbusine poisoning progress if left untreated?", "rag", "hyde")]
    [TestCase("Tell me about the different types of abyssal creatures.", "rag", "expansion")]
    [TestCase("What mechanic talents exist for submarine repairs and crafting?", "rag", "expansion")]
    [TestCase("Compare the Railgun and the Flak Cannon for fighting Endworms.", "rag", "multi_query")]
    [TestCase("Should I upgrade from the Typhon to the Winterhalter before entering the Hydrothermal Wastes?", "both", "step_back")]
    [TestCase("What are the most cost-effective turret upgrades for a mid-game submarine?", "both", "multi_query")]
    public async Task Test_ClassificationAndStrategy_AreCorrect(string query, string expectedClassification, string expectedEnhancement)
    {
        var ct = TestContext.CurrentContext.CancellationToken;
        var (actualClassification, actualEnhancement) = await _agent.AnalyzeAndRoute(query, ct);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(actualClassification, Is.EqualTo(expectedClassification));
            Assert.That(actualEnhancement, Is.EqualTo(expectedEnhancement));
        }
    }
}