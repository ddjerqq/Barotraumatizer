using Microsoft.Extensions.AI;
using OllamaSharp;
using System.Text.Json;
using System.Text.Json.Serialization;
using Barotraumatizer.Parsing;

namespace UnitTests;

public class IngestionTests
{
    private const string OllamaModel = "qwen3:14b";

    private readonly MediaWikiParser _mediaWikiParser = new();

    private static IEnumerable<string> MediaWikiPageSource()
    {
        return Directory.EnumerateFiles("SampleWikiPages");
    }

    [Test]
    [TestCaseSource(nameof(MediaWikiPageSource))]
    public async Task Test_MediaWikiParser(string fileName)
    {
        var content = await File.ReadAllTextAsync(fileName);
        var ctx = await _mediaWikiParser.ParseAsync(fileName, content);
        var result = MediaWikiParser.BuildDocument(ctx);

        var estimatedTokens = result.Length / 4;

        Console.WriteLine($"=== File: {fileName} ===");
        Console.WriteLine($"Estimated Tokens: {estimatedTokens} (~{result.Length} characters)");
        Console.WriteLine(result);
        Console.WriteLine(new string('=', 40));
    }

    [Test]
    public async Task Test_MediaWikiParser_RendersConnectionPanelSemantics()
    {
        var fileName = Path.Combine("SampleWikiPages", "Installations__Machine__Battery.md");
        var rawContent = await File.ReadAllTextAsync(fileName);
        var parsedContent = await _mediaWikiParser.ParseAsync(fileName, rawContent);

        Assert.That(parsedContent, Does.Contain("## Connection Panel"));
        Assert.That(parsedContent, Does.Contain("### Inputs"));
        Assert.That(parsedContent, Does.Contain("`power_in` (Power In)"));
        Assert.That(parsedContent, Does.Contain("Stores inputted power in the battery."));
        Assert.That(parsedContent, Does.Contain("### Outputs"));
        Assert.That(parsedContent, Does.Contain("`power_out` (Power Out)"));
        Assert.That(parsedContent, Does.Contain("signal color: red"));
    }

    [Test]
    public async Task Test_MediaWikiParser_RemovesInfoboxDuplicationAndNavFooter()
    {
        var fileName = Path.Combine("SampleWikiPages", "Game_Mechanics__Gardening__Banana.md");
        var rawContent = await File.ReadAllTextAsync(fileName);
        var parsedContent = await _mediaWikiParser.ParseAsync(fileName, rawContent);

        Assert.That(parsedContent, Does.Contain("name: Banana"));
        Assert.That(parsedContent, Does.Not.Contain("- **name:** Banana"));
        Assert.That(parsedContent, Does.Not.Contain("Gardening nav"));
    }

    [Test]
    public async Task Test_MediaWikiParser_RendersWikiTablesAsMarkdown()
    {
        var fileName = Path.Combine("SampleWikiPages", "Game_Mechanics__Gardening__Banana.md");
        var rawContent = await File.ReadAllTextAsync(fileName);
        var parsedContent = await _mediaWikiParser.ParseAsync(fileName, rawContent);

        Assert.That(parsedContent, Does.Contain("**Spawn Chances**"));
        Assert.That(parsedContent, Does.Contain("| Location | Chance |"));
        Assert.That(parsedContent, Does.Contain("| Seed Bag | 3% |"));
        Assert.That(parsedContent, Does.Not.Contain("- +Spawn Chances"));
    }

    [Test]
    public async Task Test_MediaWikiParser_PreservesNestedInfoboxVariantMetadata()
    {
        var fileName = Path.Combine("SampleWikiPages", "Installations__Vent.md");
        var rawContent = await File.ReadAllTextAsync(fileName);
        var parsedContent = await _mediaWikiParser.ParseAsync(fileName, rawContent);

        Assert.That(parsedContent, Does.Contain("identifier: vent"));
        Assert.That(parsedContent, Does.Contain("Loose Vent.identifier: loosevent"));
        Assert.That(parsedContent, Does.Contain("Loose Vent.image: Vent.png"));
        Assert.That(parsedContent, Does.Contain("Loose Vent.category: Machine"));
        Assert.That(parsedContent, Does.Contain("Loose Vent.tags: vent,hidden"));
        Assert.That(parsedContent, Does.Contain("Loose Vent.itemslots: 1 Small/Medium slot"));
    }

    [Test]
    public async Task Test_MediaWikiParser_PreservesDocumentMetadataAndGalleryUrls()
    {
        var fileName = Path.Combine(
            "SampleWikiPages",
            "Items__Deconstructible_Items__Thermal_Alien_Artifact.md");
        var rawContent = await File.ReadAllTextAsync(fileName);
        var parsedContent = await _mediaWikiParser.ParseAsync(fileName, rawContent);

        Assert.That(parsedContent, Does.Contain("GameVersion: 1.10.7.1"));
        Assert.That(parsedContent, Does.Contain("Version.search: Thermal Artifact"));
        Assert.That(parsedContent, Does.Contain(
            "FileName: Items__Deconstructible_Items__Thermal_Alien_Artifact.md"));
        Assert.That(parsedContent, Does.Contain(
            "Permalink: https://barotraumagame.com/wiki/Thermal_Alien_Artifact"));
        Assert.That(parsedContent, Does.Contain(
            "Gallery.1: https://barotraumagame.com/wiki/File:Thermal_Alien_Artifact_visual_effects.mp4?view=1"));
        Assert.That(parsedContent, Does.Contain(
            "Gallery.2: https://barotraumagame.com/wiki/File:Thermal_Alien_Artifact_visual_effects_water.mp4?view=1"));
        Assert.That(parsedContent, Does.Not.Contain("### Gallery"));
        Assert.That(parsedContent, Does.Not.Contain("File:Thermal_Alien_Artifact_visual_effects.mp4|Visual effects"));
    }

    [Test]
    public async Task Test_MediaWikiParser_IncludesUtcLastUpdatedMetadata()
    {
        var fileName = Path.Combine("SampleWikiPages", "Installations__Vent.md");
        var rawContent = await File.ReadAllTextAsync(fileName);
        var ctx = await _mediaWikiParser.ParseAsync(fileName, rawContent);
        var parsedContent = MediaWikiParser.BuildDocument(ctx);

        var match = System.Text.RegularExpressions.Regex.Match(
            parsedContent,
            @"LastUpdatedUtc: (?<timestamp>.+)");
        Assert.That(match.Success, Is.True);
        Assert.That(
            DateTimeOffset.TryParse(
                match.Groups["timestamp"].Value.Trim(),
                out var timestamp),
            Is.True);
        Assert.That(timestamp.Offset, Is.EqualTo(TimeSpan.Zero));
    }

    [Test]
    [Explicit("Requires a local Ollama server with qwen3:14b installed.")]
    [TestCaseSource(nameof(MediaWikiPageSource))]
    public async Task Test_MediaWikiParser_WithLLMComparisonToSource(string fileName)
    {
        var rawContent = await File.ReadAllTextAsync(fileName);
        var parsedContent = await _mediaWikiParser.ParseAsync(fileName, rawContent);

        IChatClient ollama = new OllamaApiClient(
            new Uri("http://localhost:11434/"),
            OllamaModel);
        var prompt =
            $$"""
            You are evaluating a MediaWiki-to-Markdown parser for a Barotrauma knowledge base.
            Compare the raw source with the parsed output and score factual preservation from
            1 to 10. Be forgiving: this is a format conversion, not a character-for-character
            comparison. Give partial credit for information that is represented in a different
            but understandable form, and do not penalize minor omissions that do not change the
            page's meaning or usefulness.

            Count metadata as preserved information when it is clearly represented. Gallery
            markup may be omitted from the body only when every gallery entry is retained as
            a metadata URL. Ignore formatting differences such as Markdown versus MediaWiki,
            headings, bolding, bullets, whitespace, link syntax, and reordered metadata.
            Do not deduct for harmless normalization, simplified markup, equivalent wording,
            or a small number of low-value omissions. Deduct proportionally for missing or
            altered identifiers, metadata, values, names, descriptions, tables, relationships,
            instructions, prose, or media entries. A single minor omission must not cause a
            large score drop.

            Use these score bands consistently:
            - 1-3: Poor preservation. Most important facts are missing, incorrect, or unusable.
            - 4-6: Partial preservation. Several important facts or one major section is missing,
              altered, or difficult to understand, but the page remains partly useful.
            - 7-8: Good preservation. The main facts and structure are present; only minor,
              localized, or low-value details are missing or imperfect. Prefer 7 or 8 here.
            - 9-10: Excellent preservation. Nearly all meaningful facts are retained accurately.
              Use 10 only when there are no meaningful omissions; use 9 for small non-critical
              omissions or minor inaccuracies.
            Choose the score within a band based on the amount and importance of information
            affected. Do not jump directly between 5 and 10. Most usable pages with only a few
            minor omissions should score 7 or 8, not 5.

            Return ONLY this JSON object, with no explanation, markdown, or reasoning:
            {
              "score": 7,
              "missingOrChangedFacts": ["up to 3 short facts, each under 12 words"],
              "reason": "one sentence under 20 words"
            }

            <rawContent>
            {{rawContent}}
            </rawContent>

            <parsedContent>
            {{parsedContent}}
            </parsedContent>
            """;

        ChatResponse response = await ollama.GetResponseAsync(
            prompt,
            new ChatOptions
            {
                ResponseFormat = ChatResponseFormat.Json,
                AdditionalProperties = new AdditionalPropertiesDictionary
                {
                    ["think"] = false,
                    ["num_predict"] = 256,
                    ["temperature"] = 0.0,
                }
            });
        var evaluationJson = ExtractEvaluationJson(response.Text);
        var evaluation = JsonSerializer.Deserialize<ParserEvaluation>(
            evaluationJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidOperationException("Ollama returned an empty evaluation.");
        Assert.That(evaluation.Score, Is.InRange(1, 10));

        Console.WriteLine($"=== {Path.GetFileName(fileName)} ===");
        Console.WriteLine(parsedContent);
        Console.WriteLine($"Score: {evaluation.Score}/10");
        Console.WriteLine($"Missing or changed facts: {string.Join("; ", evaluation.Facts)}");
        Console.WriteLine($"Reason: {evaluation.Reason}");

        switch (evaluation.Score)
        {
            case >= 8:
                Assert.Pass($"Score {evaluation.Score}/10");
                break;
            case > 6 and < 8:
                Assert.Warn($"Score {evaluation.Score}/10: {evaluation.Reason}");
                break;
            default:
                Assert.Fail($"Score {evaluation.Score}/10: {evaluation.Reason}");
                break;
        }
    }

    private static string ExtractEvaluationJson(string? responseText)
    {
        if (string.IsNullOrWhiteSpace(responseText))
        {
            throw new InvalidOperationException("Ollama returned an empty evaluation.");
        }

        for (var start = responseText.IndexOf('{'); start >= 0; start = responseText.IndexOf('{', start + 1))
        {
            var depth = 0;
            var insideString = false;
            var escaped = false;

            for (var index = start; index < responseText.Length; index++)
            {
                var character = responseText[index];

                if (insideString)
                {
                    if (escaped)
                    {
                        escaped = false;
                    }
                    else if (character == '\\')
                    {
                        escaped = true;
                    }
                    else if (character == '"')
                    {
                        insideString = false;
                    }

                    continue;
                }

                if (character == '"')
                {
                    insideString = true;
                }
                else if (character == '{')
                {
                    depth++;
                }
                else if (character == '}' && --depth == 0)
                {
                    var candidate = responseText[start..(index + 1)];
                    try
                    {
                        using var document = JsonDocument.Parse(candidate);
                        return candidate;
                    }
                    catch (JsonException)
                    {
                        break;
                    }
                }
            }
        }

        throw new InvalidOperationException(
            $"Ollama did not return a JSON evaluation. Response began with: {responseText[..Math.Min(responseText.Length, 200)]}");
    }

    private sealed record ParserEvaluation(
        [property: JsonPropertyName("score")] decimal Score,
        [property: JsonPropertyName("missingOrChangedFacts")]
        List<string>? MissingOrChangedFacts,
        [property: JsonPropertyName("reason")] string? Reason)
    {
        public IReadOnlyList<string> Facts => MissingOrChangedFacts ?? [];
    }
}