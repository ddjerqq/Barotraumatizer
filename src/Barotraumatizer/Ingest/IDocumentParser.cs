namespace Barotraumatizer.Ingest;

public interface IDocumentParser
{
    Task<string> ParseAsync(string fileName, string content, CancellationToken ct = default);
}