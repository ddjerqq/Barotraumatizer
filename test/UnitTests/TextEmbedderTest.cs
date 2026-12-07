using System.Numerics.Tensors;
using Barotraumatizer.Embed;
using Microsoft.Extensions.Logging.Abstractions;
using NUnit.Framework.Internal;
using OllamaSharp;

namespace UnitTests;

[TestFixture]
public class TextEmbedderTest
{
    private TextEmbedder _embedder;

    [SetUp]
    public void SetUp()
    {
        var ollamaApiClient = new OllamaApiClient(new Uri("http://localhost:11434"), "bge-m3");
        _embedder = new TextEmbedder(ollamaApiClient, new NullLogger<TextEmbedder>());
    }

    [Test]
    [Explicit("requires ollama")]
    [TestCase("The quick brown fox jumps over the lazy dog.", "A fast dark-colored fox leaps over a sleepy canine.")]
    [TestCase("Artificial intelligence is transforming the world.", "AI is changing the way we live and work.")]
    [TestCase("Climate change is a pressing global issue.", "Global warming is an urgent environmental concern.")]
    public async Task Embedder_Distance_Is_Close_For_Similar_Topics(string a, string b)
    {
        var ct = TestContext.CurrentContext.CancellationToken;
        
        var aEmbedding = (await _embedder.EmbedTextAsync([a], ct)).First();
        var bEmbedding = (await _embedder.EmbedTextAsync([b], ct)).First();
        
        Assert.That(TensorPrimitives.CosineSimilarity(aEmbedding, bEmbedding), Is.GreaterThan(0.75f));
    }
    
    [Test]
    [Explicit("requires ollama")]
    [TestCase("The quick brown fox jumps over the lazy dog.", "The sun is shining brightly in the sky.")]
    [TestCase("Artificial intelligence is transforming the world.", "The stock market is experiencing a downturn.")]
    [TestCase("Climate change is a pressing global issue.", "The car is red.")]
    public async Task Embedder_Distance_Is_Far_For_Dissimilar_Topics(string a, string b)
    {
        var ct = TestContext.CurrentContext.CancellationToken;
        
        var aEmbedding = (await _embedder.EmbedTextAsync([a], ct)).First();
        var bEmbedding = (await _embedder.EmbedTextAsync([b], ct)).First();
        
        Assert.That(TensorPrimitives.CosineSimilarity(aEmbedding, bEmbedding), Is.LessThan(0.6f));
    }
}