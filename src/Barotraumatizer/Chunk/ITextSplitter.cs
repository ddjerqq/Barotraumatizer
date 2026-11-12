namespace Barotraumatizer.Chunk;

public interface ITextSplitter
{
    public IEnumerable<string> SplitTextAsync(string text);
}