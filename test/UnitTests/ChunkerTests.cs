using Barotraumatizer.Chunk;
using OllamaSharp;

namespace UnitTests;

public class ChunkerTests
{
    private OverlappingTextSplitter _overlappingTextSplitter;
    private SentenceTextSplitter _sentenceTextSplitter;
    private SemanticTextSplitter _semanticTextSplitter;

    [SetUp]
    public void SetUp()
    {
        _overlappingTextSplitter = new OverlappingTextSplitter(10, 2);
        _sentenceTextSplitter = new SentenceTextSplitter();
        var ollamaApiClient = new OllamaApiClient(new Uri("http://localhost:11434"));
        _semanticTextSplitter = new SemanticTextSplitter(ollamaApiClient);
    }

    [Test]
    [TestCase("This is a test. This is only a test.", new[] { "This is a ", "a test. Th", "This is on", "only a tes", "est." })]
    public async Task OverlappingTextSplitter_SplitsCorrectly(string source, IEnumerable<string> chunks)
    {
        var chunkResults = await _overlappingTextSplitter.SplitTextAsync(source);
        Assert.That(chunkResults, Is.EquivalentTo(chunks));
    }
    
    [Test]
    [TestCase("This is a test. This is only a test.", new[] { "This is a test.", "This is only a test." })]
    public async Task SentenceTextSplitter_SplitsCorrectly(string source, IEnumerable<string> chunks)
    {
        var chunkResults = await _sentenceTextSplitter.SplitTextAsync(source);
        Assert.That(chunkResults, Is.EquivalentTo(chunks));
    }
    
    [Test]
    [Explicit("requires local ollama")]
    [TestCase("The cars are red, and the skies are yellow. Dostoyevski wrote about crime and punishment", new[] { "The cars are red, and the skies are yellow.", "Dostoyevski wrote about crime and punishment." })]
    public async Task SemanticTextSplitter_SplitsCorrectly(string source, IEnumerable<string> chunks)
    {
        var chunkResults = await _semanticTextSplitter.SplitTextAsync(source);
        Assert.That(chunkResults, Is.EquivalentTo(chunks));
    }
}