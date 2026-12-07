using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Barotraumatizer.Store;

public sealed record WikiEntry
{
    public int Id { get; set; }
    public required string Stub { get; set; }
    public required string Version { get; set; }
    public required string Url { get; set; }
    public string? Content { get; set; }
    public Dictionary<string, string> Metadata { get; set; } = [];
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;
}

internal sealed class WikiEntryConfiguration : IEntityTypeConfiguration<WikiEntry>
{
    public void Configure(EntityTypeBuilder<WikiEntry> builder)
    {
        builder.ToTable("wiki");

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .ValueGeneratedOnAdd()
            .IsRequired();

        builder.Property(x => x.Stub)
            .HasColumnName("stub")
            .IsRequired();

        builder.Property(x => x.Version)
            .HasColumnName("version")
            .HasConversion<int[]>(
                versionString => versionString.Split('.').Select(int.Parse).ToArray(),
                versionArray => string.Join('.', versionArray))
            .IsRequired();
        
        builder.Property(x => x.Url)
            .HasColumnName("url")
            .IsRequired();

        builder.Property(x => x.Content)
            .HasColumnName("content");
        
        builder.Property(x => x.Metadata)
            .HasColumnName("metadata")
            .HasColumnType("jsonb")
            .IsRequired()
            .Metadata.SetValueComparer(new ValueComparer<Dictionary<string, string>>(
                (c1, c2) => c1 != null && c2 != null && c1.Count == c2.Count && !c1.Except(c2).Any(),
                c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v.Key.GetHashCode(), v.Value.GetHashCode())),
                c => new Dictionary<string, string>(c)));

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated_at")
            .HasConversion(
                dt => dt.ToUniversalTime(),
                dt => DateTime.SpecifyKind(dt, DateTimeKind.Utc))
            .IsRequired();
    }
}