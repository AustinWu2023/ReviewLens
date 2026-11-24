namespace ReviewLens.Application.Reviews;

/// <summary>
/// 依程式碼的結構（例如類別、方法、Boolean 屬性、事件、throw、catch）產生規範檢索查詢。
/// 程式碼本身與規範文字的寫法差異很大，直接拿程式碼檢索很難命中正確章節；改寫成規範用語後各查一次再合併。
/// </summary>
public interface IGuidelineQueryBuilder
{
    /// <summary>依優先順序回傳查詢（已去除重複）；找不到可辨識的結構時回傳空清單。</summary>
    IReadOnlyList<string> BuildQueries(string code);
}
