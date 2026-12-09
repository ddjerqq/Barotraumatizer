using Barotraumatizer;
using Barotraumatizer.Chunk;
using Barotraumatizer.Embed;
using Barotraumatizer.Parsing;
using Barotraumatizer.Retrieve;
using Barotraumatizer.Scrape;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Npgsql;
using OllamaSharp;
using Pgvector;

var builder = Host.CreateApplicationBuilder();
builder.Services.AddLogging();

var postgresDataSourceBuilder = new NpgsqlDataSourceBuilder("PG__CONNECTION_STRING".FromEnvRequired());
postgresDataSourceBuilder.EnableDynamicJson();
postgresDataSourceBuilder.UseVector();
var postgresDataSource = postgresDataSourceBuilder.Build();

builder.Services.AddDbContext<AppDbContext>(options => options
    .UseNpgsql(postgresDataSource, npgsqlOptions => npgsqlOptions.UseVector()));

builder.Services.AddHttpClient("default", opt => opt.Timeout = TimeSpan.FromMinutes(5));
builder.Services.AddScoped<WikiScraper>();
builder.Services.AddScoped<SemanticMediaWikiParser>();

builder.Services.AddScoped<OllamaApiClient>(_ => new OllamaApiClient(new HttpClient
{
    BaseAddress = new Uri("OLLAMA__URL".FromEnvRequired()),
    Timeout = TimeSpan.FromMinutes(10),
}, "qwen3:14b"));
builder.Services.AddScoped<IChatClient>(isp => isp.GetRequiredService<OllamaApiClient>());
builder.Services.AddScoped<IEmbeddingGenerator<string, Embedding<float>>>(isp => isp.GetRequiredService<OllamaApiClient>());
builder.Services.AddScoped<TextEmbedder>();

builder.Services.AddHostedService<RetrievePipeline>();

var host = builder.Build();
await host.RunAsync();