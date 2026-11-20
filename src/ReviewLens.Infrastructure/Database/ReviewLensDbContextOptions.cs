using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace ReviewLens.Infrastructure.Database;

/// <summary>執行時與 dotnet-ef 設計階段共用的 DbContext 設定。</summary>
internal static class ReviewLensDbContextOptions
{
    public static NpgsqlDataSource CreateDataSource(string connectionString)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        builder.UseVector();
        return builder.Build();
    }

    public static DbContextOptionsBuilder Configure(DbContextOptionsBuilder options, NpgsqlDataSource dataSource) =>
        options
            .UseNpgsql(dataSource, npgsql =>
            {
                npgsql.UseVector();
                npgsql.MigrationsHistoryTable("__ef_migrations_history");
            })
            .UseSnakeCaseNamingConvention();
}
