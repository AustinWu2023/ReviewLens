using ReviewLens.Application.Reviews;

namespace ReviewLens.Infrastructure.Reviews.Advice;

/// <summary>
/// qwen 系列模型即使被要求使用繁體中文，仍常混用中國大陸的技術用語；
/// 在模型輸出後統一換成台灣用語。只收錄意思明確、不會誤換的詞（長詞排在前面先換）。
/// </summary>
public static class TaiwanTerms
{
    private static readonly (string From, string To)[] Terms =
    [
        ("源代碼", "原始碼"),
        // 中國大陸用「非同步」表示「沒有同步」，台灣的「非同步」是 async；遞增／遞減不會是非同步作業，只換這兩種說法。
        ("非同步的遞增", "未同步的遞增"),
        ("非同步的遞減", "未同步的遞減"),
        ("代碼", "程式碼"),
        ("異步", "非同步"),
        ("异步", "非同步"),
        ("線程", "執行緒"),
        ("對象", "物件"),
        ("數據", "資料"),
        ("信息", "資訊"),
        ("調用", "呼叫"),
        ("接口", "介面"),
        ("函數", "函式"),
        ("變量", "變數"),
        ("字符串", "字串"),
        ("字符", "字元"),
        ("惰性載入", "延遲載入"),
        ("急切載入", "積極式載入"),
        ("派生", "衍生"),
        ("批量", "批次"),
        ("拼接", "串接"),
        ("文件名稱", "檔案名稱"),
        ("文件名", "檔案名稱"),
        ("文件路徑", "檔案路徑"),
        ("異常", "例外"),
        ("實現", "實作"),
        ("優化", "最佳化"),
        ("默認", "預設"),
        ("創建", "建立"),
        ("內存", "記憶體"),
        ("緩存", "快取"),
        ("質量", "品質"),
        ("運行", "執行"),
        ("返回", "回傳"),
        ("用戶", "使用者"),
        ("事件處理程序", "事件處理常式"),
        ("最佳實踐", "最佳做法"),
        ("下劃線", "底線"),
        ("下划线", "底線"),
    ];

    public static string Normalize(string text)
    {
        foreach (var (from, to) in Terms)
        {
            text = text.Replace(from, to, StringComparison.Ordinal);
        }

        return text;
    }

    public static ReviewAdvice Normalize(ReviewAdvice advice) => new(advice.DiagnosticSuggestions.Select(s => s with { Suggestion = Normalize(s.Suggestion) }).ToList(),
        advice.Findings.Select(f => f with
        {
            Category = Normalize(f.Category),
            Message = Normalize(f.Message),
            Suggestion = f.Suggestion is null ? null : Normalize(f.Suggestion),
        }).ToList());
}
