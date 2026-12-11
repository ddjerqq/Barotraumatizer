using Barotraumatizer.Embed;
using Barotraumatizer.Generate;
using Barotraumatizer.Parsing;
using Barotraumatizer.Retrieve;
using Barotraumatizer.Scrape;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using NetCord.Gateway;
using NetCord.Hosting.Gateway;
using NetCord.Hosting.Services.ApplicationCommands;
using Npgsql;
using OllamaSharp;

namespace Barotraumatizer;

public static class HostExt
{
    extension(HostApplicationBuilder builder)
    {
        public void AddObservability()
        {
            builder.Services.AddLogging();
        }

        public void AddPersistence()
        {
            var postgresDataSourceBuilder = new NpgsqlDataSourceBuilder("PG__CONNECTION_STRING".FromEnvRequired());
            postgresDataSourceBuilder.EnableDynamicJson();
            postgresDataSourceBuilder.UseVector();
            var postgresDataSource = postgresDataSourceBuilder.Build();

            builder.Services.AddDbContext<AppDbContext>(options => options
                .UseNpgsql(postgresDataSource, npgsqlOptions => npgsqlOptions.UseVector()));
        }

        public void AddWikiScrapingCapabilities()
        {
            builder.Services.AddHttpClient("wiki-parser", opt =>
            {
                opt.Timeout = TimeSpan.FromMinutes(5);
                opt.DefaultRequestHeaders.Add("User-Agent", "Barotraumatizer/1.0");
            });

            builder.Services.AddScoped<WikiScraper>();
            builder.Services.AddScoped<SemanticMediaWikiParser>();

            builder.Services.AddHostedService<RetrievePipeline>();
        }

        public void AddAiCapabilities()
        {
            builder.Services.AddScoped<OllamaApiClient>(_ => new OllamaApiClient(new HttpClient
            {
                BaseAddress = new Uri("OLLAMA__URL".FromEnvRequired()),
                Timeout = TimeSpan.FromMinutes(10),
            }, "qwen3:14b"));

            builder.Services.AddScoped<IChatClient>(isp => isp.GetRequiredService<OllamaApiClient>());
            builder.Services.AddScoped<IEmbeddingGenerator<string, Embedding<float>>>(isp => isp.GetRequiredService<OllamaApiClient>());
            builder.Services.AddScoped<TextEmbedder>();

            builder.Services.AddScoped<BarotraumaRagAgent>();
        }

        public void AddDiscord()
        {
            builder.Services.AddDiscordGateway(options =>
            {
                options.Token = "DISCORD__TOKEN".FromEnvRequired();
                options.Intents = GatewayIntents.AllNonPrivileged;
            }).AddApplicationCommands();
        }
    }
}