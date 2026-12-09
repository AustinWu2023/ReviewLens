using AppKnowledge = ReviewLens.Application.Knowledge;

namespace ReviewLens.Api.Knowledge;

/// <summary>文件的規則類型（API 對外契約）。</summary>
public enum GuidelineKind
{
    /// <summary>官方設計與使用建議，例如 Framework Design Guidelines、非同步程式設計、DI 指引。</summary>
    DesignGuideline,

    /// <summary>C# 程式碼風格慣例，例如 coding conventions、識別項命名。</summary>
    CodingStyle,

    /// <summary>單一 Analyzer 規則（CAxxxx／IDExxxx）的說明頁。</summary>
    AnalyzerRule,
}

/// <summary>片段的規範強度（API 對外契約），取自 Framework Design Guidelines 的標記。</summary>
public enum GuidelineStrength
{
    /// <summary>✔️ DO：應該一律遵守。</summary>
    Do,

    /// <summary>✔️ CONSIDER：一般情況下應該遵守。</summary>
    Consider,

    /// <summary>❌ AVOID：一般情況下不應該這樣做。</summary>
    Avoid,

    /// <summary>❌ DO NOT：一律不應該這樣做。</summary>
    DoNot,
}

/// <summary>知識庫 metadata 的 Application ↔ API 對應。</summary>
public static class KnowledgeContractMapper
{
    public static GuidelineKind ToContract(AppKnowledge.GuidelineKind kind) => kind switch
    {
        AppKnowledge.GuidelineKind.DesignGuideline => GuidelineKind.DesignGuideline,
        AppKnowledge.GuidelineKind.CodingStyle => GuidelineKind.CodingStyle,
        AppKnowledge.GuidelineKind.AnalyzerRule => GuidelineKind.AnalyzerRule,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static AppKnowledge.GuidelineKind ToApplication(GuidelineKind kind) => kind switch
    {
        GuidelineKind.DesignGuideline => AppKnowledge.GuidelineKind.DesignGuideline,
        GuidelineKind.CodingStyle => AppKnowledge.GuidelineKind.CodingStyle,
        GuidelineKind.AnalyzerRule => AppKnowledge.GuidelineKind.AnalyzerRule,
        _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
    };

    public static GuidelineStrength ToContract(AppKnowledge.GuidelineStrength strength) => strength switch
    {
        AppKnowledge.GuidelineStrength.Do => GuidelineStrength.Do,
        AppKnowledge.GuidelineStrength.Consider => GuidelineStrength.Consider,
        AppKnowledge.GuidelineStrength.Avoid => GuidelineStrength.Avoid,
        AppKnowledge.GuidelineStrength.DoNot => GuidelineStrength.DoNot,
        _ => throw new ArgumentOutOfRangeException(nameof(strength), strength, null),
    };

    public static AppKnowledge.GuidelineStrength ToApplication(GuidelineStrength strength) => strength switch
    {
        GuidelineStrength.Do => AppKnowledge.GuidelineStrength.Do,
        GuidelineStrength.Consider => AppKnowledge.GuidelineStrength.Consider,
        GuidelineStrength.Avoid => AppKnowledge.GuidelineStrength.Avoid,
        GuidelineStrength.DoNot => AppKnowledge.GuidelineStrength.DoNot,
        _ => throw new ArgumentOutOfRangeException(nameof(strength), strength, null),
    };
}
