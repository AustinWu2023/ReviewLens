using DomainReviews = ReviewLens.Domain.Reviews;

namespace ReviewLens.Application.Reviews;

/// <summary>靜態分析使用者提交的 C# 檔案；只分析，不執行程式碼。</summary>
public interface ICodeAnalyzer
{
    /// <summary>一起分析多個檔案：同一個 Compilation，彼此的型別都能解析；結果依檔案順序回傳，每個檔案各一筆。</summary>
    /// <param name="settings">專案設定（.csproj 與 .editorconfig）；null 時使用預設的設定。</param>
    Task<IReadOnlyList<CodeAnalysisResult>> AnalyzeAsync(IReadOnlyList<SourceFile> files, ProjectSettings? settings, CancellationToken cancellationToken);

    /// <summary>只分析單一檔案。</summary>
    Task<CodeAnalysisResult> AnalyzeAsync(string fileName, string code, CancellationToken cancellationToken);
}

/// <summary>要分析的 C# 檔案。</summary>
/// <param name="FileName">檔案名稱（不含路徑）。</param>
/// <param name="Code">原始碼。</param>
public sealed record SourceFile(string FileName, string Code);

/// <summary>靜態分析結果。</summary>
/// <param name="Diagnostics">可確認的診斷，依行號排序。</param>
/// <param name="SkippedDiagnostics">因缺少參考（例如沒有一起提交的其他檔案的型別）而略過的診斷數。</param>
/// <param name="Declarations">檔案中宣告的型別與方法，用來確認 AI 對名稱的說法（例如名稱已經是複數）。</param>
public sealed record CodeAnalysisResult(
    IReadOnlyList<CodeDiagnostic> Diagnostics,
    int SkippedDiagnostics,
    IReadOnlyList<CodeDeclaration> Declarations);

/// <summary>宣告的種類（只列出需要確認名稱的種類）。</summary>
public enum DeclarationKind
{
    Type,
    Interface,
    Enum,
    Method,
    Event,
    Parameter,
    Property,
    Field,
}

/// <summary>檔案中的宣告。</summary>
/// <param name="Name">名稱（不含泛型參數）。</param>
/// <param name="Kind">種類。</param>
/// <param name="Line">名稱所在的行（從 1 開始）。</param>
/// <param name="IsFlagsEnum">列舉是否標註 <c>[Flags]</c>。</param>
/// <param name="TypeName">
/// 參數、屬性與欄位：型別名稱（去掉陣列、可為 null 與泛型參數，例如 byte[] → byte、bool? → bool）。
/// 型別與介面：基底類別或介面的名稱，每個基底各一筆（例如 class A : MemoryStream, IDisposable 有兩筆）；沒有基底時為 null。
/// 其他種類為 null。
/// </param>
/// <param name="IsControllerAction">方法：是否為 ASP.NET Core Controller 的 action（Controller 中非 static、沒有 [NonAction] 的 public 方法）。</param>
/// <param name="RequiresAuthorization">Controller 與 action：是否已要求授權（有 [Authorize]、且沒有 [AllowAnonymous]）。</param>
/// <param name="IsOverride">方法與其參數：名稱由基底型別或框架決定（override、明確介面實作、程式進入點 Main），不是作者自己取的。</param>
/// <param name="IsTestMethod">方法：由測試框架呼叫的測試、初始化或清除方法（例如 [Fact]、[Test]、[OneTimeSetUp]）。</param>
/// <param name="IsLambdaParameter">參數：是否為 lambda 或匿名方法的參數（例如 EF Core 設定的 x =&gt; x.Name）。</param>
/// <param name="IsTestHelper">方法：測試類別中非 public 的輔助方法（例如建立測試資料的 User(...)、At("08:00")），不是測試方法本身。</param>
/// <param name="IsEventHandler">方法：事件處理常式（參數為 object sender 與 XxxEventArgs e，例如 OnImportClicked、SaveButton_Click）。</param>
public sealed record CodeDeclaration(
    string Name, DeclarationKind Kind, int Line, bool IsFlagsEnum = false, string? TypeName = null, bool IsControllerAction = false,
    bool RequiresAuthorization = false, bool IsOverride = false, bool IsLambdaParameter = false, bool IsTestMethod = false,
    bool IsTestHelper = false, bool IsEventHandler = false);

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
