namespace Barotraumatizer.Generate;

public sealed record ChunkSearchHit(
    int Id,
    string ArticleSlug,
    string ArticleUrl,
    string Chunk,
    double Distance);