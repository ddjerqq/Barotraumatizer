namespace Barotraumatizer.Ingest;

public sealed class WikiDocument
{
    public string FileName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string GameVersion { get; set; } = string.Empty;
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