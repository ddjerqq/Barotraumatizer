using System.Net.Http.Json;
using System.Text.Json.Serialization;

const string ollamaUrl = "http://localhost:11434";
const string embeddingModel = "bge-m3";
const string chatModel = "qwen3:14b";

using HttpClient client = new() { BaseAddress = new Uri(ollamaUrl) };

var documents = new List<string>
{
    "Chapter 2 of the RAG book covers the .NET toolkit and building a lightweight in-memory vector store from scratch.",
    "Ollama enables running open-source models like llama3 and nomic-embed-text locally on your machine for development and testing.",
    "Cosine similarity measures the angular distance between two vectors to determine semantic relevance in a vector space."
};

Console.WriteLine("Embedding documents into memory...");
var vectorStore = new List<(string Text, float[] Vector)>();

foreach (var doc in documents)
{
    var vector = await GetEmbeddingAsync(client, embeddingModel, doc);
    vectorStore.Add((doc, vector));
}

// 3. User query
var query = "How does chapter 2 implement the vector store?";
Console.WriteLine($"\nQuery: {query}\nSearching in-memory store...");

var queryVector = await GetEmbeddingAsync(client, embeddingModel, query);

// 4. Retrieve the best matching document chunk using Cosine Similarity
var bestMatch = vectorStore
    .Select(item => (item.Text, Score: CosineSimilarity(queryVector, item.Vector)))
    .OrderByDescending(x => x.Score)
    .First();

Console.WriteLine($"Retrieved Context: \"{bestMatch.Text}\" (Score: {bestMatch.Score:F4})\n");

// 5. Construct augmented prompt and generate answer from Ollama
var prompt = $"""
              Answer the user's question using ONLY the provided context below. If you don't know, say so.

              Context:
              {bestMatch.Text}

              Question: {query}
              """;

Console.WriteLine("Generating grounded response from Ollama...");
var answer = await GenerateChatAsync(client, chatModel, prompt);
Console.WriteLine($"\nAnswer:\n{answer}");
return;


static async Task<float[]> GetEmbeddingAsync(HttpClient client, string model, string text)
{
    var request = new { model, prompt = text };
    var response = await client.PostAsJsonAsync("/api/embeddings", request);
    response.EnsureSuccessStatusCode();
    var result = await response.Content.ReadFromJsonAsync<EmbeddingResponse>();
    return result?.Embedding ?? [];
}

static async Task<string> GenerateChatAsync(HttpClient client, string model, string prompt)
{
    var request = new { model, prompt, stream = false };
    var response = await client.PostAsJsonAsync("/api/generate", request);
    response.EnsureSuccessStatusCode();
    var result = await response.Content.ReadFromJsonAsync<GenerateResponse>();
    return result?.Response ?? string.Empty;
}

static float CosineSimilarity(float[] v1, float[] v2)
{
    float dot = 0, mag1 = 0, mag2 = 0;
    for (var i = 0; i < v1.Length; i++)
    {
        dot += v1[i] * v2[i];
        mag1 += v1[i] * v1[i];
        mag2 += v2[i] * v2[i];
    }
    return dot / (MathF.Sqrt(mag1) * MathF.Sqrt(mag2));
}

internal record EmbeddingResponse([property: JsonPropertyName("embedding")] float[] Embedding);
internal record GenerateResponse([property: JsonPropertyName("response")] string Response);