using System.Diagnostics;
using System.Text.RegularExpressions;
using Common;
using Microsoft.Extensions.AI;

namespace Barotraumatizer.Parsing;

public sealed partial class SemanticMediaWikiParser(IChatClient chatClient, ILogger<SemanticMediaWikiParser> logger)
{
    private const string ParseSystemPrompt =
        """
        You are a technical documentation formatter. Your job is to convert a scraped MediaWiki article into clean, self-contained Markdown optimized for semantic chunking and retrieval.

        ### Rules
        1. **Output raw Markdown only.** Do not wrap the response in ```markdown``` code fences, and do not add conversational preamble or closing notes.
        2. **Preserve all facts and prose verbatim.** Never summarize, omit, round, or invent values. Every number, multiplier, identifier, tag, input/output pin, multi-line field value, and **every body prose paragraph and section** (`=Description=`, `=Function=`, etc.) must appear in the output. Do not merge `=Description=` or `=Function=` into `## Overview`.
        3. **Convert MediaWiki syntax to standard Markdown:**
           - Use the provided `Title` to resolve `{{PAGENAME}}` and as the `# Title` heading.
           - Headings (`= H2 =`, `== H2 ==`, `=== H3 ===`) -> `## H2`, `### H3`
           - Formatting (`'''bold'''`, `''italic''`, `<sup>-1</sup>`) -> `**bold**`, `*italic*`, `^-1` (or Unicode/plain text like `cos⁻¹(x)`)
           - Links (`{{Hyperlink|Item}}`, `{{hl|Item|s=s}}`, `[[Page|Label]]`, `[[Page]]`) -> plain text `Item` (append suffix like `s` if `s=...` is present, e.g., `Acid Burns`) or `Label` (drop wiki link syntax).
           - Omit any infobox or table field whose value is empty.
           - Strip pure wiki navigation/footer templates (e.g., `{{Electrical Nav}}`, `{{Weapons nav|...}}`, `{{Main|...}}` unless it adds topic context), as well as `stub` and `stubnote` parameters from `{{Version|...}}` (keep only the version number).
        4. **Always use Markdown tables for infoboxes and structured data:**
           - Convert all MediaWiki tables (`{| ... |}`), infoboxes (`{{Items infobox ...}}`), and structured templates (`{{Connection panel ...}}`) into valid GitHub-Flavored Markdown tables (`| Field | Value |` with `| --- | --- |`). Never convert infobox fields into bullet lists.
           - Do not add trailing semicolons (`;`) to table cell values.
           - Group related infobox fields logically under descriptive `##` or `###` headings (e.g., `## Specifications`, `## Crafting & Deconstruction`, `## Store Availability & Pricing`, `## Container Behavior`, `## Connection Panel`, `## Technical Details`).
        5. **Structure for semantic chunking:**
           - Start with `# <Title>`, followed by `Version: <version>` (if present).
           - Keep `##` and `###` sections self-contained and never split a Markdown table across headings.
           - Put the intro sentence(s) before the first `=Section=` heading under `## Overview`, and preserve every subsequent `=Section=` heading under its own `##` heading.
        """;
    private const string ComparisonSystemPrompt =
        """
        Compare RAW MediaWiki markup against CLEANED Markdown and score factual preservation from 0 to 10.

        Scoring rules:
        - 9-10: All facts, numbers, tables, identifiers, and body prose sections are preserved accurately in valid Markdown.
        - 7-8: Minor formatting quirks or 1-2 minor omissions, but all core stats and prose are intact.
        - 0-6: Missing body prose sections (e.g. Description/Function), dropped table rows/numbers, hallucinated values, or broken Markdown.
        - Do NOT penalize for stripping navigation templates ({{... nav}}), HTML comments, stub/stubnote, or wiki link syntax ({{hl|...}}, [[...]]).

        Output ONLY a single integer from 0 to 10. No words, no punctuation, no explanation.
        """;

    public async Task<string> ParseAsync(string slug, string rawContent, CancellationToken ct = default)
    {
        var title = slug.Replace('_', ' ');
        var preprocessed = HtmlCommentRegex().Replace(rawContent, string.Empty);
        preprocessed = CommentTemplateRegex().Replace(preprocessed, string.Empty);

        List<ChatMessage> messages =
        [
            new(ChatRole.System, ParseSystemPrompt),
            new(ChatRole.User, $"/no_think\nTitle: {title}\n\n{preprocessed}"),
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

        var sw = Stopwatch.StartNew();
        var response = await chatClient.GetResponseAsync(messages, options, ct);
        logger.LogInformation("Parsed {slug} in {elapsed}ms", slug, sw.ElapsedMilliseconds);
        
        return CleanOutput(response.Text);
    }
    
    public async Task<int> ScoreAsync(string slug, string rawContent, string cleanContent, CancellationToken ct = default)
    {
        List<ChatMessage> messages =
        [
            new(ChatRole.System, ComparisonSystemPrompt),
            new(ChatRole.User, $"/no_think\nRAW:\n{rawContent}\n\nCLEANED:\n{cleanContent}"),
        ];

        var options = new ChatOptions
        {
            ModelId = "LLM__MODEL".FromEnvRequired(),
            Temperature = 0.0f,
            MaxOutputTokens = 8,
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
        var text = ThinkBlockRegex().Replace(response.Text, string.Empty).Trim();
        logger.LogInformation("Scored {slug} in {elapsed}ms", slug, sw.ElapsedMilliseconds);

        var match = ScoreRegex().Match(text);
        return match.Success && int.TryParse(match.Value, out var score)
            ? Math.Clamp(score, 0, 10)
            : 0;
    }

    private static string CleanOutput(string text)
    {
        var withoutThink = ThinkBlockRegex().Replace(text, string.Empty).Trim();
        return OuterFenceRegex().Replace(withoutThink, "$1").Trim();
    }

    [GeneratedRegex(@"<!--[\s\S]*?-->")]
    private static partial Regex HtmlCommentRegex();

    [GeneratedRegex(@"\{\{c\|[^}]*\}\}", RegexOptions.IgnoreCase)]
    private static partial Regex CommentTemplateRegex();

    [GeneratedRegex(@"<think>[\s\S]*?</think>", RegexOptions.IgnoreCase)]
    private static partial Regex ThinkBlockRegex();

    [GeneratedRegex(@"^```(?:markdown|md)?\s*\r?\n([\s\S]*?)\r?\n```$", RegexOptions.IgnoreCase)]
    private static partial Regex OuterFenceRegex();
    
    [GeneratedRegex(@"\b(10|[0-9])\b")]
    private static partial Regex ScoreRegex();
}