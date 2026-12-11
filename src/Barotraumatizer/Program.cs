using Barotraumatizer;
using Barotraumatizer.Embed;
using Barotraumatizer.Generate;
using Barotraumatizer.Parsing;
using Barotraumatizer.Retrieve;
using Barotraumatizer.Scrape;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using NetCord;
using NetCord.Gateway;
using NetCord.Hosting.Gateway;
using NetCord.Hosting.Services.ApplicationCommands;
using NetCord.Rest;
using NetCord.Services.ApplicationCommands;
using Npgsql;
using OllamaSharp;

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

builder.Services.AddScoped<BarotraumaRagAgent>();
builder.Services.AddDiscordGateway(options =>
{
    options.Token = "DISCORD__TOKEN".FromEnvRequired();
    options.Intents = GatewayIntents.AllNonPrivileged;
}).AddApplicationCommands();

builder.Services.AddHostedService<RetrievePipeline>();

var host = builder.Build();

host.AddSlashCommand("wiki", "Ask a question about Barotrauma",
    async (BarotraumaRagAgent agent, ApplicationCommandContext context, [SlashCommandParameter(Description = "Your Barotrauma question")] string question) =>
    {
        await context.Interaction.SendResponseAsync(InteractionCallback.DeferredMessage(MessageFlags.Loading));
        // TODO make it interactive, like:
        // [
        //   "Analyzing prompt...",
        //   "Enhancing prompt...",
        //   "Retrieving relevant chunks",
        //   "Reranking chunks",
        //   "Augmenting prompt",
        //   "Generating",
        //   answer
        // ] 
        var answer = await agent.QueryAsync(question);
        await context.Interaction.ModifyResponseAsync(m => m.Content = answer);
    });

await host.RunAsync();