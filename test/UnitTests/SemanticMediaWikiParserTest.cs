using System.Text.Json;
using Barotraumatizer.Parsing;
using Barotraumatizer.Retrieve;
using Microsoft.Extensions.Logging.Abstractions;
using OllamaSharp;

namespace UnitTests;

[TestFixture]
public class SemanticMediaWikiParserTest
{
    private SemanticMediaWikiParser _parser;

    [SetUp]
    public void SetUp()
    {
        var chatClient = new OllamaApiClient(new Uri("http://localhost:11434"));
        _parser = new SemanticMediaWikiParser(chatClient, new NUnitLogger<SemanticMediaWikiParser>());
    }

    [Test]
    [TestCaseSource(nameof(QuarterSource))]
    [Retry(1)]
    [CancelAfter(180000)]
    [Explicit("requires ollama")]
    public async Task ParseAndScore_AchievesAtLeast8(RetrievedWikiArticle sample)
    {
        // Arrange
        var ct = TestContext.CurrentContext.CancellationToken;
        var slug = sample.Slug;
        var rawContent = sample.Content;

        // Act
        var cleanContent = await _parser.ParseAsync(slug, rawContent, ct);
        var score = await _parser.ScoreAsync(slug, rawContent, cleanContent, ct);

        // Assert
        Assert.That(score, Is.GreaterThanOrEqualTo(8));
    }

    private static IEnumerable<RetrievedWikiArticle> FullSource() =>
        Directory.EnumerateFiles("SampleWikiPages", "*.json")
            .Select(File.ReadAllText)
            .Select(json => JsonSerializer.Deserialize<RetrievedWikiArticle>(json))
            .OfType<RetrievedWikiArticle>();
    
    private static IEnumerable<RetrievedWikiArticle> HalfSource() => FullSource().Take(FullSource().Count() / 2);
    private static IEnumerable<RetrievedWikiArticle> QuarterSource() => FullSource().Take(FullSource().Count() / 4);
}