using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ReviewLens.IntegrationTests.TestSupport;

/// <summary>
/// 使用 Testing 環境啟動 API，不載入 appsettings.Development.json，
/// 因此不連線本機 PostgreSQL，CI 上也能執行。
/// </summary>
public class ApiFactory : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder) => builder.UseEnvironment("Testing");
}

/// <summary>連線字串指向不存在的資料庫，用來驗證 /health 的 Unhealthy 行為。</summary>
public sealed class UnreachableDatabaseApiFactory : ApiFactory
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("ConnectionStrings:ReviewLens", "Host=127.0.0.1;Port=1;Database=none;Username=none;Password=none;Timeout=2");
    }
}
