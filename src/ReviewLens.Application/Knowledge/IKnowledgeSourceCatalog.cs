namespace ReviewLens.Application.Knowledge;

/// <summary>允許匯入的官方文件白名單（計畫書 6.2）。</summary>
public interface IKnowledgeSourceCatalog
{
    /// <summary>白名單使用的官方 GitHub Repository，各自固定在一個 commit。</summary>
    IReadOnlyList<KnowledgeRepository> Repositories { get; }

    /// <summary>依 Repository 路徑找出白名單項目；不在白名單時回傳 null。</summary>
    KnowledgeSource? Find(string sourcePath);

    /// <summary>白名單內的所有文件。</summary>
    IReadOnlyCollection<KnowledgeSource> Sources { get; }
}

/// <summary>白名單使用的官方 GitHub Repository。</summary>
/// <param name="Name">Repository 名稱，例如 dotnet/docs、dotnet/EntityFramework.Docs。</param>
/// <param name="Url">git clone 的網址。</param>
/// <param name="Revision">固定的 commit（完整 SHA）。</param>
/// <param name="License">授權說明。</param>
/// <param name="Directory">下載到 datasets/microsoft-docs/ 下的資料夾名稱。</param>
public sealed record KnowledgeRepository(string Name, string Url, string Revision, string License, string Directory);

/// <summary>白名單內的一份文件。</summary>
/// <param name="Path">Repository 內的路徑（所有 Repository 之間不可重複）。</param>
/// <param name="LearnUrl">引用用的 Learn 網址。</param>
/// <param name="Category">分類，例如 Naming、Async。</param>
/// <param name="RuleId">對應的 CAxxxx / IDExxxx 規則編號，可為 null。</param>
/// <param name="Repository">文件所在的 Repository 名稱。</param>
/// <param name="Kind">規則類型；有規則編號的一定是 AnalyzerRule。</param>
/// <param name="TargetFramework">最低適用的目標框架（netX.Y）；null 表示不限版本。</param>
public sealed record KnowledgeSource(
    string Path,
    string LearnUrl,
    string Category,
    string? RuleId,
    string Repository = "dotnet/docs",
    GuidelineKind Kind = GuidelineKind.DesignGuideline,
    string? TargetFramework = null);
