using ReviewLens.Infrastructure.Reviews.Advice;

namespace ReviewLens.UnitTests.Reviews;

public sealed class TaiwanTermsTests
{
    [Theory]
    [InlineData("將 'Delay' 改為使用 PascalCase 沒有前綴或下劃線", "將 'Delay' 改為使用 PascalCase 沒有前置詞或底線")]
    [InlineData("調用異步方法時要 await", "呼叫非同步方法時要 await")]
    [InlineData("此程式碼對靜態欄位進行非同步的遞增操作", "此程式碼對靜態欄位進行未同步的遞增操作")]
    [InlineData("改用非同步的寫入方法", "改用非同步的寫入方法")]
    [InlineData("源代碼中的變量", "原始碼中的變數")]
    [InlineData("事件處理程序可以使用 async void", "事件處理常式可以使用 async void")]
    [InlineData("不要使用字串拼接，確保只包含合法的文件名稱字符", "不要使用字串串接，確保只包含合法的檔案名稱字元")]
    [InlineData("檢查文件名與文件路徑", "檢查檔案名稱與檔案路徑")]
    [InlineData("字符串不是字符", "字串不是字元")]
    [InlineData("存取 blog.Posts 會觸發惰性載入，應改用急切載入或批量查詢", "存取 blog.Posts 會觸發延遲載入，應改用積極式載入或批次查詢")]
    [InlineData("延遲載入會使每次迭代觸發額外的資料庫查詢", "延遲載入會使每次疊代觸發額外的資料庫查詢")]
    [InlineData("派生類別的名稱", "衍生類別的名稱")]
    public void Normalize_ReplacesMainlandTermsWithTaiwanTerms(string input, string expected) =>
        Assert.Equal(expected, TaiwanTerms.Normalize(input));

    /// <summary>過去評估中模型實際寫出的句子（節錄）。</summary>
    [Theory]
    [InlineData("將方法回傳類型從 `void` 改為 `Task`", "將方法回傳型別從 `void` 改為 `Task`")]
    [InlineData("使用 'await' 表達式以非阻塞方式獲取任務結果。", "使用 'await' 運算式以非阻塞方式取得任務結果。")]
    [InlineData("將依賴於 Scoped 的服務改為透過依賴注入取得", "將相依於 Scoped 的服務改為透過相依性注入取得")]
    [InlineData("違反了「不要將作用域服務作為單例」", "違反了「不要將範圍服務作為單一執行個體」")]
    [InlineData("改為在需要時直接實例化 Report，或將狀態移至服務實例中", "改為在需要時直接具現化 Report，或將狀態移至服務執行個體中")]
    [InlineData("請移除類型前綴，並移除 'Ex' 後綴", "請移除型別前置詞，並移除 'Ex' 尾碼")]
    [InlineData("違反了不允許在標識符中使用縮寫的規範", "違反了不允許在識別項中使用縮寫的規範")]
    [InlineData("這會造成顯著的性能問題與額外開銷", "這會造成顯著的效能問題與額外負擔")]
    [InlineData("但未顯式移除快取項目，也沒有隱式的延遲載入", "但未明確移除快取項目，也沒有隱含的延遲載入")]
    [InlineData("可考慮重新拋出，或改為捕獲更具體的例外", "可考慮重新擲回，或改為攔截更具體的例外")]
    [InlineData("該枚舉包含位欄位，請以 Include 分別加載相關實體", "該列舉包含位欄位，請以 Include 分別載入相關實體")]
    [InlineData("將 'Expensive' 列表改為執行緒安全的集合，避免並行訪問", "將 'Expensive' 清單改為執行緒安全的集合，避免並行存取")]
    [InlineData("請避免在同步上下文中阻塞，也不要在非同步上下文中使用", "請避免在同步處理內容中阻塞，也不要在非同步前後文中使用")]
    [InlineData("鎖定 this 會增加死鎖風險", "鎖定 this 會增加死結風險")]
    [InlineData("以 Is 開頭的布尔屬性，以支持多執行緒寫入", "以 Is 開頭的布林屬性，以支援多執行緒寫入")]
    [InlineData("將字面量替換為參數佔位符，或使用非同步適配器", "將常值替換為參數預留位置，或使用非同步配接器")]
    [InlineData("內存不足時會在迴圈內存取資料庫", "記憶體不足時會在迴圈內存取資料庫")]
    public void Normalize_ReplacesTermsObservedInModelOutput(string input, string expected) =>
        Assert.Equal(expected, TaiwanTerms.Normalize(input));

    /// <summary>模型偶爾整句寫成簡體字，或在繁體字中夾雜簡體字：先逐字轉成繁體，再換成台灣用語。</summary>
    [Theory]
    [InlineData(
        "在多线程应用程序中，对静态字段使用 ++ 运算符可能导致竞态条件。建议改用 System.Threading.Interlocked.Increment 方法来确保线程安全。",
        "在多執行緒應用程式中，對靜態欄位使用 ++ 運算子可能導致競爭條件。建議改用 System.Threading.Interlocked.Increment 方法來確保執行緒安全。")]
    [InlineData("將 'Value' 重命名为 'TValue'。", "將 'Value' 重新命名為 'TValue'。")]
    [InlineData("请改用 System.Collections.Concurrent 命名空间下的线程安全集合类", "請改用 System.Collections.Concurrent 命名空間下的執行緒安全集合類")]
    public void Normalize_ConvertsSimplifiedChinese(string input, string expected) =>
        Assert.Equal(expected, TaiwanTerms.Normalize(input));

    /// <summary>在繁體中文也有意思的字不轉換。</summary>
    [Theory]
    [InlineData("每公里的費用")]
    [InlineData("表面上沒有問題")]
    [InlineData("台灣的系統")]
    [InlineData("批准後才執行")]
    public void Normalize_KeepsCharactersValidInTraditionalChinese(string text) =>
        Assert.Equal(text, TaiwanTerms.Normalize(text));
}
