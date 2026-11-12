using System.Diagnostics.CodeAnalysis;

namespace Barotraumatizer.Chunk;

public sealed class FixedSizeTextSplitter(int size) : ITextSplitter
{
    public IEnumerable<string> SplitTextAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text))
            yield break;

        for (var i = 0; i < text.Length; i += size)
        {
            var chunkSize = Math.Min(size, text.Length - i);
            yield return text.Substring(i, chunkSize);
        }
    }
}