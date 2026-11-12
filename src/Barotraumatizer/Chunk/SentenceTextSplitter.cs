using System.Text.RegularExpressions;

namespace Barotraumatizer.Chunk;

public sealed partial class SentenceTextSplitter : ITextSplitter
{
    public IEnumerable<string> SplitTextAsync(string text)
    {
        return SentenceRegex().Split(text);
    }

    [GeneratedRegex(@"(?<=[.!?])\s+")]
    private static partial Regex SentenceRegex();
}