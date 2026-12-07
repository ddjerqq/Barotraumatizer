namespace Barotraumatizer.Parsing;

public sealed class MediaWikiParseContext(WikiDocument document)
{
    public WikiDocument Document { get; } = document;
    public List<string> Lines { get; } = [];
    public List<string> InfoboxLines { get; } = [];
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