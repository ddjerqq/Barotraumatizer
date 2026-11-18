using System.Text.RegularExpressions;

namespace Barotraumatizer.Chunk;

public sealed partial class SentenceTextSplitter : ITextSplitter
{
    public Task<IEnumerable<string>> SplitTextAsync(string text, CancellationToken ct = default)
    {
        return Task.FromResult(SentenceRegex().Split(text).AsEnumerable());
    }

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceRegex();
}