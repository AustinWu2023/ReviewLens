using DomainReviews = ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews;

/// <summary>靜態分析使用者提交的單一 C# 檔案；只分析，不執行程式碼。</summary>
public interface ICodeAnalyzer
{
    Task<CodeAnalysisResult> AnalyzeAsync(string fileName, string code, CancellationToken cancellationToken);
}

/// <summary>靜態分析結果。</summary>
/// <param name="Diagnostics">可確認的診斷，依行號排序。</param>
/// <param name="SkippedDiagnostics">因單檔分析缺少參考（例如找不到其他檔案的型別）而略過的診斷數。</param>
public sealed record CodeAnalysisResult(IReadOnlyList<CodeDiagnostic> Diagnostics, int SkippedDiagnostics);

/// <summary>單一診斷。</summary>
/// <param name="Id">診斷編號，例如 CS1998、CA2000、RL0001。</param>
/// <param name="Title">規則名稱。</param>
/// <param name="Message">診斷訊息（英文）。</param>
/// <param name="Severity">嚴重程度。</param>
/// <param name="StartLine">起始行（從 1 開始）。</param>
/// <param name="EndLine">結束行。</param>
/// <param name="Category">分類，例如 Compiler、Reliability、Naming。</param>
/// <param name="GuidelinePaths">規則本身對應的官方文件（dotnet/docs 路徑）；CA / IDE 規則另由白名單的 ruleId 對應。</param>
/// <param name="Suggestion">規則直接產生的修正方式（繁體中文）。有值時不需要請 LLM 撰寫建議，結果固定、也不增加耗時。</param>
public sealed record CodeDiagnostic(
    string Id,
    string Title,
    string Message,
    DomainReviews.FindingSeverity Severity,
    int StartLine,
    int EndLine,
    string Category,
    IReadOnlyList<string> GuidelinePaths,
    string? Suggestion = null);
