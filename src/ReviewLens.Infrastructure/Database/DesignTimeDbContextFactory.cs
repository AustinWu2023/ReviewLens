using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace ReviewLens.Infrastructure.Database;

/// <summary>
/// 供 dotnet-ef 建立 Migration 使用，不需要啟動 API。
/// 連線字串取自環境變數 ConnectionStrings__ReviewLens，未設定時使用 docker-compose.yml 的本機預設值。
/// </summary>
internal sealed class DesignTimeDbContextFactory : IDesignTimeDbContextFactory<ReviewLensDbContext>
{
    private const string LocalConnectionString =
        "Host=localhost;Port=5432;Database=reviewlens;Username=reviewlens;Password=local_dev_password";

    public ReviewLensDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__ReviewLens") ?? LocalConnectionString;
        var options = new DbContextOptionsBuilder<ReviewLensDbContext>();
        ReviewLensDbContextOptions.Configure(options, ReviewLensDbContextOptions.CreateDataSource(connectionString));
        return new ReviewLensDbContext(options.Options);
    }
}
