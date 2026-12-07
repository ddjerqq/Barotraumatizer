using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Barotraumatizer.Store;

public sealed record Article
{
    public required string Slug { get; set; }
    public required string Version { get; set; }
    public required string Url { get; set; }
    public string? RawContent { get; set; }
    public string? CleanContent { get; set; }
    public string[] Categories { get; set; } = [];
    public Dictionary<string, string> Metadata { get; set; } = [];
    public DateTime UpdatedAt { get; set; } = DateTime.UtcNow;

    public List<ArticleChunk> Chunks { get; set; } = [];
}

internal sealed class ArticleConfiguration : IEntityTypeConfiguration<Article>
{
    public void Configure(EntityTypeBuilder<Article> builder)
    {
        builder.ToTable("articles");

        builder.HasKey(x => x.Slug);
        builder.Property(x => x.Slug)
            .HasColumnName("slug")
            .IsRequired();

        builder.Property(x => x.Version)
            .HasColumnName("version")
            .HasConversion<short[]>(
                versionString => versionString.Split('.').Where(s => s.All(char.IsDigit)).Select(short.Parse).ToArray(),
                versionArray => string.Join('.', versionArray))
            .IsRequired();

        builder.Property(x => x.Url)
            .HasColumnName("url")
            .IsRequired();

        builder.Property(x => x.RawContent)
            .HasColumnName("raw_content");

        builder.Property(x => x.CleanContent)
            .HasColumnName("clean_content");

        builder.Property(x => x.Categories)
            .HasColumnName("categories")
            .HasColumnType("text[]")
            .IsRequired();

        builder.Property(x => x.Metadata)
            .HasColumnName("metadata")
            .HasColumnType("jsonb")
            .IsRequired()
            .Metadata.SetValueComparer(new ValueComparer<Dictionary<string, string>>(
                (c1, c2) => c1 != null && c2 != null && c1.Count == c2.Count && !c1.Except(c2).Any(),
                c => c.Aggregate(0, (a, v) => HashCode.Combine(a, v.Key.GetHashCode(), v.Value.GetHashCode())),
                c => new Dictionary<string, string>(c)));

        builder.Property(x => x.UpdatedAt)
            .HasColumnName("updated")
            .HasColumnType("timestamp with time zone")
            .HasDefaultValueSql("now()")
            .IsRequired();
    }
}