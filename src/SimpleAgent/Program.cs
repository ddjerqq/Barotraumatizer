using System.Threading.Channels;
using Common;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OllamaSharp;
using SimpleAgent;

var builder = Host.CreateApplicationBuilder(args);

var ollamaUri = new Uri("OLLAMA__URL".FromEnvRequired());
var model = "LLM__MODEL".FromEnvRequired();

builder.Services
    .AddChatClient(new OllamaApiClient(ollamaUri, model))
    .UseFunctionInvocation();

builder.Services.AddHttpClient<StatusApiClient>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.Add("Accept", "application/json");
    client.DefaultRequestHeaders.Add("User-Agent", "SimpleAgent/1.0");
});

builder.Services.AddScoped<AgentTools>();

var channel = Channel.CreateUnbounded<string>();
builder.Services.AddSingleton(channel);

builder.Services.AddHostedService<AgentWorker>();
builder.Services.AddHostedService<ConsoleWriterWorker>();

using var host = builder.Build();
await host.RunAsync();