using Barotraumatizer.Parsing;
using Barotraumatizer.Scrape;
using Barotraumatizer.Store;
using Microsoft.EntityFrameworkCore;

namespace Barotraumatizer.Retrieve;

public sealed class MediaWikiRetrieverBackgroundService(IServiceScopeFactory ispFactory, ILogger<MediaWikiRetrieverBackgroundService> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var scope = ispFactory.CreateAsyncScope();
                await using var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
                using var http = scope.ServiceProvider.GetRequiredService<HttpClient>();
                using var scraper = scope.ServiceProvider.GetRequiredService<WikiScraper>();
                var parser = scope.ServiceProvider.GetRequiredService<MediaWikiParser>();

                var wikiEntries = await db.WikiEntries
                    .Where(x => x.UpdatedAt <= DateTime.UtcNow.AddDays(-7))
                    .OrderBy(x => x.Id)
                    .Take(100)
                    .ToListAsync(ct);

                logger.LogInformation("Retrieved {Count} entries to update", wikiEntries.Count);


                foreach (var entry in wikiEntries)
                {
                    var entryContent = await scraper.FetchContentFor(entry.Url, ct);
                    var document = await parser.ParseAsync(entry.Stub, entryContent, ct);
                    var cleanContent = MediaWikiParser.BuildDocument(document);

                    var (a, b, c, d) = document.Document.GameVersion;
                    var newVersion = $"{a}.{b}.{c}.{d}";
                    var oldVersion = entry.Version;

                    // this needs to be outside the version comparison,
                    // because we don't want to keep hitting the same documents again and again,
                    // that have been dormant for long
                    entry.UpdatedAt = DateTime.UtcNow;

                    if (newVersion != oldVersion)
                    {
                        entry.Version = newVersion;
                        entry.Metadata = document.Document.Metadata;
                        entry.Content = cleanContent;

                        logger.LogInformation("Updated {Stub} ({OldVersion} -> {NewVersion}) Last updated at: {UpdatedAt}", entry.Stub, oldVersion, entry.Version, entry.UpdatedAt);
                    }
                }

                var rowsAffected = await db.SaveChangesAsync(ct);
                logger.LogInformation("Saved changes to database, {RowsAffected} rows affected", rowsAffected);
            }
            catch (Exception ex)
            {
                logger.LogError(ex, "An error occurred while retrieving and updating wiki entries");
            }
            finally
            {
                await Task.Delay(TimeSpan.FromMinutes(1), ct);
            }
        }
    }
}