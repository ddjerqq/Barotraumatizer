using Barotraumatizer;
using Barotraumatizer.Discord;

var builder = Host.CreateApplicationBuilder();

builder.AddObservability();
builder.AddPersistence();
builder.AddAiCapabilities();
builder.AddDiscord();

// Disabled, as we have already scraped the wiki
// builder.AddWikiScrapingCapabilities();

var host = builder.Build();

host.InitializeDiscordGateway();
host.MapWikiCommands();

await host.RunAsync();