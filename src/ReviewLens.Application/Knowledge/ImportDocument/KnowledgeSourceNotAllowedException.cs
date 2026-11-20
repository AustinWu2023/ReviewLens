namespace ReviewLens.Application.Knowledge.ImportDocument;

/// <summary>匯入的文件不在白名單內，或來源網址與白名單記錄不符。</summary>
/// <param name="field">有問題的欄位，例如 SourcePath、SourceUrl。</param>
public sealed class KnowledgeSourceNotAllowedException(string field, string message) : Exception(message)
{
    public string Field { get; } = field;
}
