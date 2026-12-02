namespace ReviewLens.Domain.Knowledge;

/// <summary>
/// 文件的規則類型（計畫書 6.4 第 6 點）。版本限定不是另一種類型，而是以 <see cref="KnowledgeDocument.TargetFramework"/>
/// 標示最低適用版本，因此任何類型的文件都可以同時是版本限定。
/// </summary>
public enum GuidelineKind
{
    /// <summary>官方設計與使用建議，例如 Framework Design Guidelines、非同步程式設計、DI 指引。</summary>
    DesignGuideline,

    /// <summary>C# 程式碼風格慣例，例如 coding conventions、識別項命名。</summary>
    CodingStyle,

    /// <summary>單一 Analyzer 規則（CAxxxx／IDExxxx）的說明頁，一定有 <see cref="KnowledgeDocument.RuleId"/>。</summary>
    AnalyzerRule,
}
