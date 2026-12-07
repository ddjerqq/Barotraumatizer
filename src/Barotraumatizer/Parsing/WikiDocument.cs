namespace Barotraumatizer.Parsing;

public sealed class WikiDocument
{
    public string FileName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public (short, short, short, short) GameVersion { get; set; } = (0, 0, 0, 0);
    public Dictionary<string, string> Metadata { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public string CleanedContent { get; set; } = string.Empty;

    public override string ToString()
    {
        return $"""
                # {Title}
                {string.Join("\n", Metadata.Select(kv => $"{kv.Key}: {kv.Value}"))}

                {CleanedContent}
                """;
    }
}