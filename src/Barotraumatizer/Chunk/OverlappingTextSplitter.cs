namespace Barotraumatizer.Chunk;

public sealed class OverlappingTextSplitter(int chunkSize, int overlap) : ITextSplitter
{
    public Task<IEnumerable<string>> SplitTextAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Task.FromResult(Enumerable.Empty<string>());

        List<string> chunks = [];
        for (var i = 0; i < text.Length; i += chunkSize - overlap)
        {
            chunks.Add(text.Substring(i, Math.Min(chunkSize, text.Length - i)));
        }

        return Task.FromResult(chunks.AsEnumerable());
    }
}