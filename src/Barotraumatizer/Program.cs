using Barotraumatizer;
using Barotraumatizer.Parsing;
using Barotraumatizer.Retrieve;
using Barotraumatizer.Scrape;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;
using Npgsql;

var builder = Host.CreateApplicationBuilder();
builder.Services.AddLogging();
builder.Services.AddDbContext<AppDbContext>(options => options
    .UseNpgsql(new NpgsqlDataSourceBuilder("PG__CONNECTION_STRING".FromEnvRequired()).EnableDynamicJson().Build()));

builder.Services.AddScoped<WikiScraper>();
builder.Services.AddScoped<MediaWikiParser>();
builder.Services.AddHostedService<MediaWikiRetrieverBackgroundService>();
builder.Services.AddHttpClient();

var host = builder.Build();
await host.RunAsync();