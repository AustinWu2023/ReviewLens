using DomainKnowledge = ReviewLens.Domain.Knowledge;

namespace ReviewLens.Application.Knowledge;

/// <summary>文件的規則類型（Application 對外的資料契約，對應 Domain 的 GuidelineKind）。</summary>
public enum GuidelineKind
{
    /// <summary>官方設計與使用建議。</summary>
    DesignGuideline,

    /// <summary>C# 程式碼風格慣例。</summary>
    CodingStyle,

    /// <summary>單一 Analyzer 規則（CAxxxx／IDExxxx）的說明頁。</summary>
    AnalyzerRule,
}

/// <summary>片段的規範強度（Application 對外的資料契約，對應 Domain 的 GuidelineStrength）。</summary>
public enum GuidelineStrength
{
    /// <summary>✔️ DO。</summary>
    Do,

    /// <summary>✔️ CONSIDER。</summary>
    Consider,

    /// <summary>❌ AVOID。</summary>
    Avoid,

    /// <summary>❌ DO NOT。</summary>
    DoNot,
}

/// <summary>知識庫 metadata 的 Domain ↔ Application 對應。</summary>
public static class KnowledgeMetadataMapper
{
    public static GuidelineKind ToKind(DomainKnowledge.GuidelineKind kind) => kind switch
    {
        DomainKnowledge.GuidelineKind.DesignGuideline => GuidelineKind.DesignGuideline,
        DomainKnowledge.GuidelineKind.CodingStyle => GuidelineKind.CodingStyle,
        DomainKnowledge.GuidelineKind.AnalyzerRule => GuidelineKind.AnalyzerRule,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static DomainKnowledge.GuidelineKind ToDomain(GuidelineKind kind) => kind switch
    {
        GuidelineKind.DesignGuideline => DomainKnowledge.GuidelineKind.DesignGuideline,
        GuidelineKind.CodingStyle => DomainKnowledge.GuidelineKind.CodingStyle,
        GuidelineKind.AnalyzerRule => DomainKnowledge.GuidelineKind.AnalyzerRule,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static GuidelineStrength? ToStrength(DomainKnowledge.GuidelineStrength? strength) => strength switch
    {
        null => null,
        DomainKnowledge.GuidelineStrength.Do => GuidelineStrength.Do,
        DomainKnowledge.GuidelineStrength.Consider => GuidelineStrength.Consider,
        DomainKnowledge.GuidelineStrength.Avoid => GuidelineStrength.Avoid,
        DomainKnowledge.GuidelineStrength.DoNot => GuidelineStrength.DoNot,
        _ => throw new ArgumentOutOfRangeException(nameof(strength), strength, null),
    };

    public static DomainKnowledge.GuidelineStrength ToDomain(GuidelineStrength strength) => strength switch
    {
        GuidelineStrength.Do => DomainKnowledge.GuidelineStrength.Do,
        GuidelineStrength.Consider => DomainKnowledge.GuidelineStrength.Consider,
        GuidelineStrength.Avoid => DomainKnowledge.GuidelineStrength.Avoid,
        GuidelineStrength.DoNot => DomainKnowledge.GuidelineStrength.DoNot,
        _ => throw new ArgumentOutOfRangeException(nameof(strength), strength, null),
    };
}
