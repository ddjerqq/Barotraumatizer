namespace Barotraumatizer.Chunk;

public interface ITextSplitter
{
    Task<IEnumerable<string>> SplitTextAsync(string text, CancellationToken ct = default);
}