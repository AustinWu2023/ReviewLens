using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using ReviewLens.Domain.Common;
using ReviewLens.Domain.Knowledge;
using ReviewLens.Domain.Reviews;

namespace ReviewLens.Infrastructure.Reviews;

internal sealed class CodeReviewConfiguration : IEntityTypeConfiguration<CodeReview>
{
    public void Configure(EntityTypeBuilder<CodeReview> builder)
    {
        builder.ToTable("code_reviews");
        builder.HasKey(r => r.Id);
        builder.Property(r => r.Id).HasConversion(id => id.Value, value => new ReviewId(value)).ValueGeneratedNever();

        builder.Property(r => r.FileName).HasMaxLength(SourceFileName.MaxLength).IsRequired()
            .HasConversion(f => f.Value, value => SourceFileName.Create(value));
        builder.Property(r => r.TargetFramework).HasMaxLength(100);
        builder.Property(r => r.InputHash).HasMaxLength(64).IsRequired()
            .HasConversion(h => h.Value, value => ContentHash.FromHex(value));
        builder.Property(r => r.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(r => r.Summary).IsRequired();
        builder.Property(r => r.ModelName).HasMaxLength(200);
        builder.Property(r => r.CreatedAt).IsRequired();
        builder.Property(r => r.CompletedAt);

        // Finding 是 Value Object，隨 Review 一起讀寫，存成 jsonb。
        // 引用的知識片段只保存識別碼：文件重新匯入後片段會換新，因此不建立外鍵。
        builder.Ignore(r => r.Findings);
        builder.Property<List<ReviewFinding>>("_findings")
            .HasColumnName("findings")
            .HasColumnType("jsonb")
            .IsRequired()
            .HasConversion(
                findings => ReviewFindingJson.Serialize(findings),
                json => ReviewFindingJson.Deserialize(json),
                new ValueComparer<List<ReviewFinding>>(
                    (a, b) => ReviewFindingJson.Serialize(a!) == ReviewFindingJson.Serialize(b!),
                    findings => ReviewFindingJson.Serialize(findings).GetHashCode(),
                    findings => ReviewFindingJson.Deserialize(ReviewFindingJson.Serialize(findings))));

        builder.HasIndex(r => r.CreatedAt);
    }
}

/// <summary>ReviewFinding 與 jsonb 之間的轉換；JSON 結構由這裡定義，不受 Domain 型別改名影響。</summary>
internal static class ReviewFindingJson
{
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    public static string Serialize(List<ReviewFinding> findings) =>
        JsonSerializer.Serialize(findings.Select(ToRecord).ToList(), Options);

    public static List<ReviewFinding> Deserialize(string json) =>
        (JsonSerializer.Deserialize<List<FindingRecord>>(json, Options) ?? []).Select(ToDomain).ToList();

    private static FindingRecord ToRecord(ReviewFinding f) => new(
        f.Lines.Start,
        f.Lines.End,
        f.Severity.ToString(),
        f.Category,
        f.Message,
        f.Suggestion,
        f.DiagnosticId,
        f.Evidence.ToString(),
        f.References.Select(r => new ReferenceRecord(r.Title, r.Url, r.ChunkId?.Value)).ToList());

    private static ReviewFinding ToDomain(FindingRecord r) => new(
        new LineRange(r.StartLine, r.EndLine),
        Enum.Parse<FindingSeverity>(r.Severity),
        r.Category,
        r.Message,
        r.Suggestion,
        r.DiagnosticId,
        Enum.Parse<EvidenceLevel>(r.Evidence),
        r.References.Select(x => new FindingReference(x.Title, x.Url, x.ChunkId is { } id ? new KnowledgeChunkId(id) : null)).ToList());

    private sealed record FindingRecord(
        int StartLine,
        int EndLine,
        string Severity,
        string Category,
        string Message,
        string? Suggestion,
        string? DiagnosticId,
        string Evidence,
        List<ReferenceRecord> References);

    private sealed record ReferenceRecord(string Title, string Url, Guid? ChunkId);
}
