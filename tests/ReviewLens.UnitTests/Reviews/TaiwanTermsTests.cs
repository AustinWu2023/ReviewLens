using ReviewLens.Infrastructure.Reviews.Advice;

namespace ReviewLens.UnitTests.Reviews;

public sealed class TaiwanTermsTests
{
    [Theory]
    [InlineData("將 'Delay' 改為使用 PascalCase 沒有前綴或下劃線", "將 'Delay' 改為使用 PascalCase 沒有前綴或底線")]
    [InlineData("調用異步方法時要 await", "呼叫非同步方法時要 await")]
    [InlineData("源代碼中的變量", "原始碼中的變數")]
    [InlineData("事件處理程序可以使用 async void", "事件處理常式可以使用 async void")]
    public void Normalize_ReplacesMainlandTermsWithTaiwanTerms(string input, string expected) =>
        Assert.Equal(expected, TaiwanTerms.Normalize(input));
}
