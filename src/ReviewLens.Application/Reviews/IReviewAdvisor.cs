using ReviewLens.Application.Knowledge;

namespace ReviewLens.Application.Reviews;

/// <summary>
/// 請 LLM 根據程式碼、Roslyn 診斷與官方文件片段提供 Review 建議（計畫書 9.3）。
/// 實作只負責呼叫模型與解析回應；回應是否可信（行號、引用、分類）由 Application 驗證。
/// </summary>
public interface IReviewAdvisor
{
    /// <summary>使用的模型名稱，會記錄在 Review 上。</summary>
    string ModelName { get; }

    /// <summary>
    /// 伺服器預設是否允許模型提出 Roslyn 以外的額外問題（AI 規範檢查）；請求可以用
    /// <see cref="ReviewAdviceRequest.AllowAdditionalFindings"/> 個別開啟或關閉。不允許時，回應中的額外問題一律捨棄。
    /// </summary>
    bool AllowsAdditionalFindings { get; }

    /// <summary>送給模型的程式碼長度上限（字元），取決於模型的 context 長度；超過時只做 Roslyn 分析與官方引用。</summary>
    int MaxCodeLength => CreateReview.CreateReviewHandler.MaxCodeLengthForAdvice;

    /// <exception cref="ReviewAdviceFormatException">模型回應不是預期的 JSON 格式。</exception>
    Task<ReviewAdvice> AdviseAsync(ReviewAdviceRequest request, CancellationToken cancellationToken);
}

/// <summary>提供給模型的內容。診斷與文件片段以短代號（D1、E1）標示，模型只能引用這些代號。</summary>
/// <param name="Declarations">Roslyn 解析出的宣告；規範檢查會逐一列出，避免模型只判斷其中一個名稱。</param>
/// <param name="AllowAdditionalFindings">這次是否請模型提出額外問題；null 時沿用 <see cref="IReviewAdvisor.AllowsAdditionalFindings"/>。</param>
public sealed record ReviewAdviceRequest(
    string FileName,
    string Code,
    IReadOnlyList<LabeledDiagnostic> Diagnostics,
    IReadOnlyList<LabeledEvidence> Evidence,
    IReadOnlyList<CodeDeclaration>? Declarations = null,
    bool? AllowAdditionalFindings = null);

public sealed record LabeledDiagnostic(string Label, CodeDiagnostic Diagnostic);

public sealed record LabeledEvidence(string Label, KnowledgeSearchHit Hit);

/// <summary>模型的回應（尚未驗證）。</summary>
/// <param name="DiagnosticSuggestions">針對 Roslyn 診斷的改善建議。</param>
/// <param name="Findings">模型額外提出的問題。</param>
public sealed record ReviewAdvice(
    IReadOnlyList<DiagnosticSuggestion> DiagnosticSuggestions,
    IReadOnlyList<AdvisedFinding> Findings);

public sealed record DiagnosticSuggestion(string DiagnosticLabel, string Suggestion);

/// <param name="Quote">模型引用的規範原文；有值時必須出現在引用的官方片段中，否則不採用。</param>
/// <param name="Identifier">規範檢查回報的程式碼元素（名稱或程式碼）；驗證說法點名的宣告時一併參考。</param>
public sealed record AdvisedFinding(
    int StartLine,
    int EndLine,
    string Severity,
    string Category,
    string Message,
    string? Suggestion,
    IReadOnlyList<string> EvidenceLabels,
    string? Quote = null,
    string? Identifier = null);

/// <summary>模型回應不是預期的 JSON 格式。</summary>
public sealed class ReviewAdviceFormatException(string message, Exception? innerException = null) : Exception(message, innerException);
