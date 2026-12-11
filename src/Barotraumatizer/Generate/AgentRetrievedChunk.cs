namespace Barotraumatizer.Generate;

internal sealed record AgentRetrievedChunk(string ArticleSlug, string ArticleUrl, string Chunk, double RrfScore, double BestDistance);