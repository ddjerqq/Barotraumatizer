using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pgvector;

namespace Barotraumatizer.Store;

public sealed record ArticleChunk
{
    public int Id { get; set; }
    public required string Chunk { get; set; }
    public required Vector Embedding { get; set; }
    public required string ArticleSlug { get; set; }
    public Article Article { get; set; } = null!;
}

// how to query using HNSW
// var queryVector = new Vector(queryEmbedding);
//
// var topMatches = await db.ArticleChunks
//     .Include(c => c.Article)
//     .OrderBy(c => c.Embedding.CosineDistance(queryVector))
//     .Take(5)
//     .ToListAsync(ct);

internal sealed class ArticleChunkConfiguration : IEntityTypeConfiguration<ArticleChunk>
{
    public void Configure(EntityTypeBuilder<ArticleChunk> builder)
    {
        builder.ToTable("article_chunks");

        builder.HasKey(x => x.Id)
            .HasName("article_chunks_pk");

        builder.Property(x => x.Id)
            .HasColumnName("id")
            .UseIdentityAlwaysColumn();

        builder.Property(x => x.Chunk)
            .HasColumnName("chunk")
            .IsRequired();

        builder.Property(x => x.Embedding)
            .HasColumnName("embedding")
            .HasColumnType("vector(1024)")
            .IsRequired();

        builder.Property(x => x.ArticleSlug)
            .HasColumnName("article_slug")
            .IsRequired();

        builder.HasOne(x => x.Article)
            .WithMany(x => x.Chunks)
            .HasForeignKey(x => x.ArticleSlug)
            .HasConstraintName("article_chunks_wiki_slug_fk")
            .OnDelete(DeleteBehavior.Cascade);

        builder.HasIndex(x => x.Embedding)
            .HasDatabaseName("idx_article_chunks_embedding")
            .HasMethod("hnsw")
            .HasOperators("vector_cosine_ops");

        builder.HasIndex(x => x.ArticleSlug)
            .HasDatabaseName("idx_article_chunks_article_slug");
    }
}