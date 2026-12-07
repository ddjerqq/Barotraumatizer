using Microsoft.EntityFrameworkCore;

namespace Barotraumatizer.Store;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<WikiEntry> WikiEntries => Set<WikiEntry>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);
        modelBuilder.ApplyConfiguration(new WikiEntryConfiguration());
    }
}