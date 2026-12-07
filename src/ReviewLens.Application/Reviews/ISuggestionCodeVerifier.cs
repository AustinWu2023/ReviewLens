namespace ReviewLens.Application.Reviews;

/// <summary>
/// 確認 AI 建議中的程式碼片段能用在使用者的程式碼中：在建議所在的位置以編譯器推測繫結（不執行程式碼），
/// 找出一定無法編譯的寫法，例如以 new 建立抽象型別（new DbParameter()）、存取型別沒有的成員。
/// 無法確定的情況（名稱無法解析、型別來自沒有提交的檔案或套件）一律視為沒有問題。
/// </summary>
public interface ISuggestionCodeVerifier
{
    /// <returns>依建議的順序，每個建議各一筆：程式碼一定無法編譯時為原因，否則為 null。</returns>
    IReadOnlyList<string?> Verify(SourceFile file, ProjectSettings? settings, IReadOnlyList<SuggestionLocation> suggestions);
}

/// <summary>要確認的建議。</summary>
/// <param name="Line">建議針對的行（從 1 開始）：程式碼片段以這一行所在的位置推測繫結，可以使用這裡看得到的區域變數。</param>
/// <param name="Suggestion">建議的內容（中文說明與程式碼混合）。</param>
public sealed record SuggestionLocation(int Line, string Suggestion);
