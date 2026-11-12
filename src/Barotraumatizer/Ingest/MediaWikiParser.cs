using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;

namespace Barotraumatizer.Ingest;

public sealed class MediaWikiParseContext(WikiDocument document)
{
    public WikiDocument Document { get; } = document;
    public List<string> Lines { get; } = [];
    public List<string> InfoboxLines { get; } = [];
    public List<string> Versions { get; } = [];
    public List<string> Categories { get; } = [];
    public bool InsideGallery { get; set; }
    public bool InsideTable { get; set; }
    public bool InsideInfobox { get; set; }
    public int InfoboxDepth { get; set; }
    public bool InsideConnectionPanel { get; set; }
    public Dictionary<string, string> ConnectionPanelFields { get; } =
        new(StringComparer.OrdinalIgnoreCase);
    public string? CurrentInfoboxKey { get; set; }
    public string? CurrentInfoboxPrefix { get; set; }
    public int InfoboxInstanceCount { get; set; }
    public List<string> TableHeaders { get; } = [];
    public List<List<string>> TableRows { get; } = [];
    public List<string> CurrentTableRow { get; } = [];
    public string? TableCaption { get; set; }
}

public sealed class MediaWikiParser : IDocumentParser
{
    public async Task<string> ParseAsync(string fileName, string rawContent, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();

        var context = new MediaWikiParseContext(CreateDocument(fileName));
        var preparedContent = ExpandPageName(rawContent, context.Document.Title);

        foreach (var sourceLine in SplitLines(preparedContent))
        {
            ct.ThrowIfCancellationRequested();
            ProcessSourceLine(sourceLine, context);
        }

        return BuildDocument(context);
    }

    private static WikiDocument CreateDocument(string fileName) =>
        CreateDocumentWithMetadata(fileName);

    private static WikiDocument CreateDocumentWithMetadata(string fileName)
    {
        var documentFileName = Path.GetFileName(fileName);
        var pageName = Path.GetFileNameWithoutExtension(documentFileName)
            .Split("__", StringSplitOptions.RemoveEmptyEntries)
            .Last();
        var document = new WikiDocument
        {
            FileName = documentFileName,
            Title = Path.GetFileNameWithoutExtension(documentFileName)
                .Replace("__", " > ")
                .Replace("_", " "),
        };

        document.Metadata["FileName"] = documentFileName;
        document.Metadata["GameVersion"] = string.Empty;
        document.Metadata["LastUpdatedUtc"] = DateTime.UtcNow.ToString("O", CultureInfo.InvariantCulture);
        document.Metadata["Permalink"] = $"https://barotraumagame.com/wiki/{pageName}";
        return document;
    }

    private static string ExpandPageName(string content, string title)
    {
        var pageName = title.Split(" > ").Last();
        return content.Replace("{{PAGENAME}}", pageName, StringComparison.OrdinalIgnoreCase);
    }

    private static string[] SplitLines(string content) =>
        content.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);

    private void ProcessSourceLine(string sourceLine, MediaWikiParseContext context)
    {
        var trimmed = NormalizeLine(sourceLine);

        if (TryProcessVersion(trimmed, context) ||
            TryProcessCategory(trimmed, context) ||
            TryProcessConnectionPanel(trimmed, context) ||
            TryProcessInfobox(trimmed, context) ||
            TryProcessGallery(trimmed, context) ||
            TryProcessTable(trimmed, context) ||
            IsIgnorableLine(trimmed))
        {
            return;
        }

        AddProcessedLine(context, sourceLine);
    }

    private static string NormalizeLine(string line) =>
        line.Trim()
            .Replace("__NOTOC__", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Replace("__TOC__", string.Empty, StringComparison.OrdinalIgnoreCase)
            .Trim();

    private bool TryProcessVersion(string line, MediaWikiParseContext context)
    {
        if (!line.StartsWith("{{Version|", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var match = Regex.Match(line, @"\{\{Version\|([^}]*)\}\}", RegexOptions.IgnoreCase);
        var content = match.Success ? match.Groups[1].Value : line;
        var parts = content.Split('|', StringSplitOptions.RemoveEmptyEntries);
        var version = parts.FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(version)) context.Document.GameVersion = version.Trim();
        if (!string.IsNullOrWhiteSpace(version))
        {
            context.Document.Metadata["GameVersion"] = version.Trim();
        }

        foreach (var parameter in parts.Skip(1))
        {
            var keyValue = parameter.Split(new[] { '=' }, 2);
            if (keyValue.Length == 2)
            {
                context.Document.Metadata[$"Version.{keyValue[0].Trim()}"] = keyValue[1].Trim();
            }
        }

        context.Versions.Add(string.Join("; ", parts.Select(part => part.Trim())));
        return true;
    }

    private static bool TryProcessCategory(string line, MediaWikiParseContext context)
    {
        var matches = Regex.Matches(line, @"\[\[Category:([^\]]+)\]\]", RegexOptions.IgnoreCase);
        foreach (Match match in matches)
        {
            context.Categories.Add(match.Groups[1].Value.Trim());
        }

        return matches.Count > 0 &&
               line.Trim('[', ']').StartsWith("Category:", StringComparison.OrdinalIgnoreCase);
    }

    private bool TryProcessInfobox(string line, MediaWikiParseContext context)
    {
        if (!context.InsideInfobox && IsInfoboxStart(line))
        {
            StartInfobox(line, context, ExtractInfoboxPrefix(line));
        }
        else if (context.InsideInfobox && IsNestedInfoboxStart(line))
        {
            StartInfobox(line, context, ExtractInfoboxPrefix(line));
        }

        if (!context.InsideInfobox)
        {
            return false;
        }

        AddInfoboxField(line, context);
        AddInfoboxContinuation(line, context);
        context.InfoboxDepth += BraceDelta(line);
        if (context.InfoboxDepth <= 0)
        {
            context.InsideInfobox = false;
            context.InfoboxLines.Clear();
            context.CurrentInfoboxKey = null;
        }

        return true;
    }

    private static void StartInfobox(
        string line,
        MediaWikiParseContext context,
        string? prefix)
    {
        context.InsideInfobox = true;
        context.CurrentInfoboxPrefix = prefix;
        context.InfoboxInstanceCount++;
        context.InfoboxLines.Add($"## {ExtractTemplateName(line)}");
    }

    private static bool IsNestedInfoboxStart(string line) =>
        line.Contains("}}|", StringComparison.Ordinal) &&
        Regex.IsMatch(line, @"\{\{\s*[^|}]*infobox", RegexOptions.IgnoreCase);

    private static string? ExtractInfoboxPrefix(string line)
    {
        var tabsMatch = Regex.Match(
            line,
            @"\{\{\s*Infobox\s+Tabs\s*\|\s*([^|}]+)\s*\|\s*\{\{",
            RegexOptions.IgnoreCase);
        if (tabsMatch.Success)
        {
            return tabsMatch.Groups[1].Value.Trim();
        }

        var nestedMatch = Regex.Match(
            line,
            @"\}\}\s*\|\s*([^|}]+)\s*\|\s*\{\{",
            RegexOptions.IgnoreCase);
        return nestedMatch.Success ? nestedMatch.Groups[1].Value.Trim() : null;
    }

    private bool TryProcessConnectionPanel(string line, MediaWikiParseContext context)
    {
        if (!context.InsideConnectionPanel &&
            line.StartsWith("{{Connection panel", StringComparison.OrdinalIgnoreCase))
        {
            context.InsideConnectionPanel = true;
            context.ConnectionPanelFields.Clear();
        }

        if (!context.InsideConnectionPanel)
        {
            return false;
        }

        AddConnectionPanelField(line, context);
        if (line.Contains("}}", StringComparison.Ordinal))
        {
            context.InsideConnectionPanel = false;
            AddConnectionPanel(context);
        }

        return true;
    }

    private static void AddConnectionPanelField(string line, MediaWikiParseContext context)
    {
        if (!line.StartsWith("|"))
        {
            return;
        }

        var parts = line[1..].Split(new[] { '=' }, 2);
        if (parts.Length == 2)
        {
            context.ConnectionPanelFields[parts[0].Trim()] = parts[1].Trim();
        }
    }

    private void AddConnectionPanel(MediaWikiParseContext context)
    {
        context.Lines.Add("## Connection Panel");
        AddConnectionGroup(context, "input", "Inputs");
        AddConnectionGroup(context, "output", "Outputs");
    }

    private void AddConnectionGroup(
        MediaWikiParseContext context,
        string direction,
        string heading)
    {
        var connections = context.ConnectionPanelFields
            .Where(field => Regex.IsMatch(field.Key, $@"^{direction}\d+$"))
            .OrderBy(field => int.Parse(Regex.Match(field.Key, @"\d+").Value))
            .ToList();

        if (connections.Count == 0)
        {
            return;
        }

        context.Lines.Add($"### {heading}");
        foreach (var connection in connections)
        {
            var number = Regex.Match(connection.Key, @"\d+").Value;
            var port = connection.Value;
            var tooltip = GetConnectionField(context, $"{direction}{number}tt");
            var color = GetConnectionField(context, $"{direction}{number}color");
            var semanticName = GetSemanticConnectionName(port);
            var details = new List<string> { $"`{port}` ({semanticName})" };

            if (!string.IsNullOrWhiteSpace(color))
            {
                details.Add($"signal color: {color}");
            }

            var description = CleanInlineMarkup(tooltip);
            if (!string.IsNullOrWhiteSpace(description))
            {
                details.Add(description);
            }

            context.Lines.Add($"- **{string.Join(" - ", details)}**");
        }
    }

    private static string GetConnectionField(MediaWikiParseContext context, string key) =>
        context.ConnectionPanelFields.TryGetValue(key, out var value) ? value : string.Empty;

    private static string GetSemanticConnectionName(string port)
    {
        var normalized = port.Replace('_', ' ').Replace("%", " percent", StringComparison.Ordinal);
        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        return string.Join(' ', words.Select(word =>
            word.Length == 0 ? word : char.ToUpperInvariant(word[0]) + word[1..]));
    }

    private void AddInfoboxField(string line, MediaWikiParseContext context)
    {
        if (!line.StartsWith("|"))
        {
            return;
        }

        var parts = line[1..].Split(new[] { '=' }, 2);
        if (parts.Length != 2)
        {
            return;
        }

        var key = parts[0].Trim();
        var value = CleanInlineMarkup(parts[1].Trim());
        if (string.IsNullOrWhiteSpace(value))
        {
            return;
        }

        context.InfoboxLines.Add($"- **{key}:** {value}");
        var metadataKey = GetMetadataKey(context, key);
        context.Document.Metadata[metadataKey] = value;
        context.CurrentInfoboxKey = key;
    }

    private static string GetMetadataKey(MediaWikiParseContext context, string key)
    {
        return context.InfoboxInstanceCount > 1 &&
               !string.IsNullOrWhiteSpace(context.CurrentInfoboxPrefix)
            ? $"{context.CurrentInfoboxPrefix}.{key}"
            : key;
    }

    private static void AddInfoboxContinuation(string line, MediaWikiParseContext context)
    {
        if (line.StartsWith("|") ||
            line.StartsWith("{{") ||
            line.StartsWith("}}") ||
            line.StartsWith("<!--"))
        {
            return;
        }

        var continuation = CleanInlineMarkup(line);
        if (string.IsNullOrWhiteSpace(continuation) ||
            context.CurrentInfoboxKey is null ||
            !context.Document.Metadata.TryGetValue(
                GetMetadataKey(context, context.CurrentInfoboxKey),
                out var currentValue))
        {
            return;
        }

        context.Document.Metadata[GetMetadataKey(context, context.CurrentInfoboxKey)] =
            $"{currentValue} {continuation}".Trim();
    }

    private bool TryProcessGallery(string line, MediaWikiParseContext context)
    {
        if (line.StartsWith("<gallery", StringComparison.OrdinalIgnoreCase))
        {
            context.InsideGallery = true;
            return true;
        }

        if (line.EndsWith("</gallery>", StringComparison.OrdinalIgnoreCase))
        {
            context.InsideGallery = false;
            return true;
        }

        if (!context.InsideGallery)
        {
            return false;
        }

        var galleryItem = CleanInlineMarkup(line);
        var mediaName = galleryItem
            .Split('|', 2, StringSplitOptions.TrimEntries)[0]
            .Trim();
        if (!string.IsNullOrWhiteSpace(mediaName))
        {
            var galleryIndex = context.Document.Metadata.Keys
                .Count(key => key.StartsWith("Gallery.", StringComparison.OrdinalIgnoreCase)) + 1;
            context.Document.Metadata[$"Gallery.{galleryIndex}"] = BuildMediaUrl(mediaName);
        }
        return true;
    }

    private static string BuildMediaUrl(string mediaName)
    {
        var normalizedMediaName = mediaName.TrimStart(':');
        var normalizedName = normalizedMediaName.StartsWith("File:", StringComparison.OrdinalIgnoreCase)
            ? normalizedMediaName
            : $"File:{normalizedMediaName}";
        return $"https://barotraumagame.com/wiki/{normalizedName}?view=1";
    }

    private bool TryProcessTable(string line, MediaWikiParseContext context)
    {
        if (line.StartsWith("{|", StringComparison.Ordinal))
        {
            context.InsideTable = true;
            context.TableHeaders.Clear();
            context.TableRows.Clear();
            context.CurrentTableRow.Clear();
            context.TableCaption = null;
            return true;
        }

        if (line.StartsWith("|}", StringComparison.Ordinal))
        {
            FlushTableRow(context);
            context.InsideTable = false;
            AddMarkdownTable(context);
            return true;
        }

        if (!context.InsideTable)
        {
            return false;
        }

        if (line.StartsWith("|-", StringComparison.Ordinal))
        {
            FlushTableRow(context);
            return true;
        }

        if (line.StartsWith("|+", StringComparison.Ordinal))
        {
            context.TableCaption = CleanInlineMarkup(line[2..].Trim());
            return true;
        }

        var header = line.StartsWith("!", StringComparison.Ordinal);
        var separator = header ? "!!" : "||";
        var cellText = line[1..].Trim();
        foreach (var rawCell in cellText.Split(separator))
        {
            var cell = CleanInlineMarkup(rawCell.Trim());
            if (!string.IsNullOrWhiteSpace(cell))
            {
                context.CurrentTableRow.Add(cell);
            }
        }

        return true;
    }

    private static void FlushTableRow(MediaWikiParseContext context)
    {
        if (context.CurrentTableRow.Count == 0)
        {
            return;
        }

        if (context.TableHeaders.Count == 0 && context.TableRows.Count == 0)
        {
            context.TableHeaders.AddRange(context.CurrentTableRow);
        }
        else
        {
            context.TableRows.Add([.. context.CurrentTableRow]);
        }

        context.CurrentTableRow.Clear();
    }

    private static void AddMarkdownTable(MediaWikiParseContext context)
    {
        if (context.TableHeaders.Count == 0)
        {
            return;
        }

        context.Lines.Add("### Table");
        if (!string.IsNullOrWhiteSpace(context.TableCaption))
        {
            context.Lines.Add($"**{context.TableCaption}**");
        }

        context.Lines.Add($"| {string.Join(" | ", context.TableHeaders)} |");
        context.Lines.Add($"| {string.Join(" | ", context.TableHeaders.Select(_ => "---"))} |");
        foreach (var row in context.TableRows)
        {
            context.Lines.Add($"| {string.Join(" | ", row)} |");
        }
    }

    private bool IsIgnorableLine(string line) =>
        line.Equals("__TOC__", StringComparison.OrdinalIgnoreCase) ||
        line.Equals("__NOTOC__", StringComparison.OrdinalIgnoreCase) ||
        line.StartsWith("<references", StringComparison.OrdinalIgnoreCase) ||
        IsNavigationTemplate(line);

    private static bool IsNavigationTemplate(string line)
    {
        var match = Regex.Match(line, @"^\{\{\s*([^|}]+)", RegexOptions.IgnoreCase);
        return match.Success &&
               (match.Groups[1].Value.Contains(" nav", StringComparison.OrdinalIgnoreCase) ||
                match.Groups[1].Value.EndsWith("nav", StringComparison.OrdinalIgnoreCase));
    }

    private void AddProcessedLine(MediaWikiParseContext context, string line)
    {
        var processedLine = ProcessLine(line);
        if (!string.IsNullOrWhiteSpace(processedLine)) context.Lines.Add(processedLine);
    }

    private static string BuildDocument(MediaWikiParseContext context)
    {
        context.Document.CleanedContent = string.Join("\n", context.Lines);
        return context.Document.ToString();
    }

    private static bool IsInfoboxStart(string line) =>
        line.StartsWith("{{", StringComparison.Ordinal) &&
        line.Contains("infobox", StringComparison.OrdinalIgnoreCase);

    private static string ExtractTemplateName(string line)
    {
        var match = Regex.Match(line, @"^\{\{\s*([^|}]+)");
        return match.Success ? match.Groups[1].Value.Trim() : "Infobox";
    }

    private static int BraceDelta(string line) =>
        Regex.Matches(line, @"\{\{").Count - Regex.Matches(line, @"\}\}").Count;

    private static string ProcessLine(string line)
    {
        if (line.TrimStart().StartsWith("=") && line.TrimEnd().EndsWith("="))
        {
            var leadingEquals = line.TrimStart().TakeWhile(c => c == '=').Count();
            var headingText = line.Trim('=', ' ');
            return $"{new string('#', Math.Min(leadingEquals, 6))} {CleanInlineMarkup(headingText)}";
        }

        var cleaned = CleanInlineMarkup(line)
            .Replace("'''", "**", StringComparison.Ordinal)
            .Replace("''", "*", StringComparison.Ordinal);
        return cleaned.Trim();
    }

    private static string CleanInlineMarkup(string text)
    {
        text = Regex.Replace(text, @"<!--\s*(.*?)\s*-->", "$1", RegexOptions.Singleline);
        text = Regex.Replace(text, @"<br\s*/?>", "\n", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"<abbr[^>]*>(.*?)</abbr>", "$1", RegexOptions.IgnoreCase | RegexOptions.Singleline);
        text = Regex.Replace(text, @"\[\[File:([^\]|]+)(?:\|([^\]]+))?\]\]", match =>
        {
            var options = match.Groups[2].Success ? $" ({match.Groups[2].Value.Replace("|", ", ")})" : string.Empty;
            return $"Image: {match.Groups[1].Value}{options}";
        }, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\[\[(?:[^\]:]+\:)?([^\]|]+)\|([^\]]+)\]\]", "$2");
        text = Regex.Replace(text, @"\[\[([^\]]+)\]\]", "$1");
        text = Regex.Replace(text, @"\{\{(?:hl|Hyperlink)\|([^}]+)\}\}", match =>
        {
            var parts = match.Groups[1].Value.Split('|');
            var label = parts[0].Trim();
            var details = parts.Skip(1)
                .Where(part => !string.IsNullOrWhiteSpace(part))
                .Select(part => part.Trim());
            var suffix = string.Join(" | ", details);
            return string.IsNullOrWhiteSpace(suffix) ? $"**{label}**" : $"**{label}** ({suffix})";
        }, RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\{\{Key\|([^}]+)\}\}", "[$1]", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\{\{str\|([^}]+)\}\}", match => match.Groups[1].Value.Replace("|", " | "), RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\{\{RelatedTalents\|([^}]+)\}\}", "Related talents: $1", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\{\{(?:Recipes|GardeningTable)\|?([^}]*)\}\}", match =>
            string.IsNullOrWhiteSpace(match.Groups[1].Value) ? match.Value[2..^2] : $"{match.Value[2..match.Value.IndexOf('|')]}: {match.Groups[1].Value}", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\{\{v\|([^}]+)\}\}", "$1", RegexOptions.IgnoreCase);
        text = Regex.Replace(text, @"\{\{([^}|]+)(?:\|([^}]*))?\}\}", match =>
            string.IsNullOrWhiteSpace(match.Groups[2].Value)
                ? match.Groups[1].Value.Trim()
                : $"{match.Groups[1].Value.Trim()}: {match.Groups[2].Value.Trim().Replace("|", " | ")}");
        text = Regex.Replace(text, @"</?[a-z][^>]*>", string.Empty, RegexOptions.IgnoreCase);
        text = WebUtility.HtmlDecode(text);
        return Regex.Replace(text, @"[ \t]+", " ").Trim();
    }
}