using OllamaSharp;
using OllamaSharp.Models;

namespace Barotraumatizer.Embed;

public sealed class OllamaEmbedder(OllamaApiClient ollamaApiClient)
{
    public async Task<List<float[]>> EmbedTextAsync(IEnumerable<string> content, CancellationToken ct = default)
    {
        var response = await ollamaApiClient.EmbedAsync(new EmbedRequest
        {
            Model = "bge-m3",
            Input = content.ToList(),
            Options = new RequestOptions
            {
                NumGpu = 99,
                NumBatch = 10,
            },
        }, ct);

        return response.Embeddings;
    }
}