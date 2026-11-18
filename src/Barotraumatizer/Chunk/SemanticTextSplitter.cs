using System.Text.Json;
using Microsoft.Extensions.AI;
using OllamaSharp;

namespace Barotraumatizer.Chunk;

public sealed class SemanticTextSplitter(OllamaApiClient ollamaApiClient) : ITextSplitter
{
    private const string SystemPrompt =
        """
        You are a text splitter that splits text into chunks based on semantic meaning. 
        You will be given a text and you will return a list of chunks that are semantically meaningful. 
        Each chunk should be a complete sentence or paragraph. 
        The chunks should be as long as possible without losing semantic meaning. 
        The chunks should be returned in the order they appear in the text. 
        The chunks should be returned as a JSON array of strings.
        """;

    public async Task<IEnumerable<string>> SplitTextAsync(string text, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(text))
            return Enumerable.Empty<string>();

        var message = $"{SystemPrompt}\n\n{text}";
        var response = await ollamaApiClient.GetResponseAsync(message, new ChatOptions
        {
            ModelId = "qwen3:14b",
        }, ct);

        var chunks = JsonSerializer.Deserialize<IEnumerable<string>>(response.Text);
        return chunks ?? Enumerable.Empty<string>();
    }
}