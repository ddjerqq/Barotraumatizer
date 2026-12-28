using System.Text;
using Barotraumatizer.Embed;
using Barotraumatizer.Generate;
using Barotraumatizer.Parsing;
using Barotraumatizer.Retrieve;
using Barotraumatizer.Scrape;
using Barotraumatizer.Store;
using Barotraumatizer.Telemetry;
using Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using NetCord.Gateway;
using NetCord.Hosting.Gateway;
using NetCord.Hosting.Services.ApplicationCommands;
using Npgsql;
using OllamaSharp;
using OpenTelemetry.Exporter;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

namespace Barotraumatizer;

public static class HostExt
{
    extension(HostApplicationBuilder builder)
    {
        public void AddObservability()
        {
            builder.Services.AddLogging();

            var publicKey = "LANGFUSE_PUBLIC_KEY".FromEnvRequired();
            var secretKey = "LANGFUSE_SECRET_KEY".FromEnvRequired();
            var baseUrl = "LANGFUSE_BASE_URL".FromEnvRequired();
            
            var authToken = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{publicKey}:{secretKey}"));
            
            AppContext.SetSwitch("Microsoft.SemanticKernel.Experimental.GenAI.EnableOTelDiagnosticsSensitive", true);
            
            builder.Services.AddOpenTelemetry()
                .ConfigureResource(resource => resource.AddService("barotraumatizer"))
                .WithTracing(tracing =>
                {
                    tracing
                        .AddSource(BarotraumatizerTelemetry.AgentSourceName)
                        .AddSource(BarotraumatizerTelemetry.AiClientSourceName)
                        .AddOtlpExporter(options =>
                        {
                            options.Endpoint = new Uri($"{baseUrl}/api/public/otel/v1/traces");
                            options.Protocol = OtlpExportProtocol.HttpProtobuf;
                            options.Headers = $"Authorization=Basic {authToken},x-langfuse-ingestion-version=4";
                        });
                });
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
            }, "LLM__MODEL".FromEnvRequired()));

            builder.Services.AddSingleton<IChatClient>(sp =>
            {
                IChatClient innerClient = sp.GetRequiredService<OllamaApiClient>();;

                return innerClient.AsBuilder()
                    .UseOpenTelemetry(
                        sourceName: BarotraumatizerTelemetry.AiClientSourceName,
                        configure: cfg => cfg.EnableSensitiveData = true)
                    .Build(sp);
            });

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