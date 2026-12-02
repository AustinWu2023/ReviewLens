using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NpgsqlTypes;
using Pgvector;
using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;

namespace ReviewLens.Infrastructure.Knowledge;

internal sealed class KnowledgeDocumentConfiguration : IEntityTypeConfiguration<KnowledgeDocument>
{
    public void Configure(EntityTypeBuilder<KnowledgeDocument> builder)
    {
        builder.ToTable("knowledge_documents");
        builder.HasKey(d => d.Id);
        builder.Property(d => d.Id).HasConversion(id => id.Value, value => new KnowledgeDocumentId(value)).ValueGeneratedNever();

        builder.Property(d => d.Title).HasMaxLength(500).IsRequired();
        builder.Property(d => d.SourceUrl).HasMaxLength(2000).IsRequired();
        builder.Property(d => d.SourcePath).HasMaxLength(1000);
        builder.Property(d => d.SourceKey).HasMaxLength(2000).IsRequired();
        builder.Property(d => d.SourceRevision).HasMaxLength(200);
        builder.Property(d => d.Category).HasMaxLength(100);
        builder.Property(d => d.RuleId).HasMaxLength(10).HasConversion(r => r!.Value, value => RuleId.Create(value));
        builder.Property(d => d.TargetFramework).HasMaxLength(100);
        builder.Property(d => d.Kind).HasConversion<string>().HasMaxLength(30).IsRequired();
        builder.Property(d => d.ContentHash).HasMaxLength(64).IsRequired()
            .HasConversion(h => h.Value, value => ContentHash.FromHex(value));
        builder.Property(d => d.ImportedAt).IsRequired();

        // 同一份文件只能存在一筆；重新匯入新版本時會先刪除舊版。
        builder.HasIndex(d => d.SourceKey).IsUnique();

        builder.HasMany(d => d.Chunks)
            .WithOne()
            .HasForeignKey(c => c.DocumentId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Navigation(d => d.Chunks).HasField("_chunks").UsePropertyAccessMode(PropertyAccessMode.Field);
    }
}

internal sealed class KnowledgeChunkConfiguration : IEntityTypeConfiguration<KnowledgeChunk>
{
    /// <summary>向量欄位維度，需與 Embedding 模型輸出一致（bge-m3 為 1024）。</summary>
    public const int EmbeddingDimensions = 1024;

    /// <summary>向量存在資料庫的 shadow property，不放進 Domain 模型。</summary>
    public const string Embedding = "Embedding";

    public const string EmbeddingModel = "EmbeddingModel";

    /// <summary>全文檢索用的 tsvector（由資料庫自動產生），同樣是 shadow property。</summary>
    public const string SearchVector = "SearchVector";

    public void Configure(EntityTypeBuilder<KnowledgeChunk> builder)
    {
        builder.ToTable("knowledge_chunks");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.Id).HasConversion(id => id.Value, value => new KnowledgeChunkId(value)).ValueGeneratedNever();
        builder.Property(c => c.DocumentId).HasConversion(id => id.Value, value => new KnowledgeDocumentId(value));
        builder.Property(c => c.ChunkIndex).IsRequired();
        builder.Property(c => c.Heading).HasMaxLength(500);
        builder.Property(c => c.Content).IsRequired();
        builder.Property(c => c.Strength).HasConversion<string>().HasMaxLength(20);

        builder.Property<Vector?>(Embedding).HasColumnType($"vector({EmbeddingDimensions})");
        builder.Property<string?>(EmbeddingModel).HasMaxLength(200);

        // 全文檢索：英文斷詞，章節標題（A）權重高於內容（B）。由資料庫在寫入時自動產生。
        builder.Property<NpgsqlTsVector>(SearchVector)
            .HasComputedColumnSql(
                "setweight(to_tsvector('english', coalesce(heading, '')), 'A') || setweight(to_tsvector('english', content), 'B')",
                stored: true);
        builder.HasIndex(SearchVector).HasMethod("gin");

        builder.HasIndex(c => new { c.DocumentId, c.ChunkIndex }).IsUnique();

        // HNSW + cosine：查詢時必須使用相同的距離（CosineDistance，即 <=> 運算子）才會用到索引。
        builder.HasIndex(Embedding).HasMethod("hnsw").HasOperators("vector_cosine_ops");
    }
}
