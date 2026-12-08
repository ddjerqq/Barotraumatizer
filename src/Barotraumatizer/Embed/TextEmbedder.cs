using System.Diagnostics;
using Microsoft.Extensions.AI;

namespace Barotraumatizer.Embed;

public sealed class TextEmbedder(IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator, ILogger<TextEmbedder> logger)
{
    public async Task<float[]> EmbedTextAsync(string text, CancellationToken ct = default)
    {
        var options = new EmbeddingGenerationOptions
        {
            ModelId = "bge-m3",
            AdditionalProperties = new AdditionalPropertiesDictionary
            {
                ["num_gpu"] = 999,
                ["num_batch"] = 10,
                ["keep_alive"] = "10m",
            },
        };

        var sw = Stopwatch.StartNew();
        var response = await embeddingGenerator.GenerateAsync(text, options, ct);
        var vector = response.Vector.ToArray();
        logger.LogInformation("Embedded text with size {Size} in {elapsed}ms", text.Length, sw.ElapsedMilliseconds);
        return vector;
    }
}