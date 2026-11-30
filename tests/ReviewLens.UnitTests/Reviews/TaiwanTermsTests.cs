using ReviewLens.Infrastructure.Reviews.Advice;

namespace ReviewLens.UnitTests.Reviews;

public sealed class TaiwanTermsTests
{
    [Theory]
    [InlineData("將 'Delay' 改為使用 PascalCase 沒有前綴或下劃線", "將 'Delay' 改為使用 PascalCase 沒有前綴或底線")]
    [InlineData("調用異步方法時要 await", "呼叫非同步方法時要 await")]
    [InlineData("此程式碼對靜態欄位進行非同步的遞增操作", "此程式碼對靜態欄位進行未同步的遞增操作")]
    [InlineData("改用非同步的寫入方法", "改用非同步的寫入方法")]
    [InlineData("源代碼中的變量", "原始碼中的變數")]
    [InlineData("事件處理程序可以使用 async void", "事件處理常式可以使用 async void")]
    [InlineData("不要使用字串拼接，確保只包含合法的文件名稱字符", "不要使用字串串接，確保只包含合法的檔案名稱字元")]
    [InlineData("檢查文件名與文件路徑", "檢查檔案名稱與檔案路徑")]
    [InlineData("字符串不是字符", "字串不是字元")]
    [InlineData("存取 blog.Posts 會觸發惰性載入，應改用急切載入或批量查詢", "存取 blog.Posts 會觸發延遲載入，應改用積極式載入或批次查詢")]
    [InlineData("派生類別的名稱", "衍生類別的名稱")]
    public void Normalize_ReplacesMainlandTermsWithTaiwanTerms(string input, string expected) =>
        Assert.Equal(expected, TaiwanTerms.Normalize(input));
}
