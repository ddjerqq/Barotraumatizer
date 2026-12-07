using System.Text.Json.Serialization;

namespace Barotraumatizer.Retrieve;

public sealed record RetrievedWikiArticle(
    [property: JsonPropertyName("slug")] string Slug,
    [property: JsonPropertyName("version")] string? Version,
    [property: JsonPropertyName("url")] string Url,
    [property: JsonPropertyName("categories")] string[] Categories,
    [property: JsonPropertyName("content")] string Content,
    [property: JsonPropertyName("metadata")] Dictionary<string, string> Metadata);