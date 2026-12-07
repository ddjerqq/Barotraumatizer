using System.Diagnostics;
using Microsoft.Extensions.AI;

namespace Barotraumatizer.Embed;

public sealed class TextEmbedder(IEmbeddingGenerator<string, Embedding<float>> embeddingGenerator, ILogger<TextEmbedder> logger)
{
    public async Task<List<float[]>> EmbedTextAsync(IEnumerable<string> chunks, CancellationToken ct = default)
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
        var response = await embeddingGenerator.GenerateAsync(chunks, options, ct);
        logger.LogInformation("Embedded {count} chunks in {elapsed}ms", response.Count, sw.ElapsedMilliseconds);
        
        return response.Select(e => e.Vector.ToArray()).ToList();
    }
}