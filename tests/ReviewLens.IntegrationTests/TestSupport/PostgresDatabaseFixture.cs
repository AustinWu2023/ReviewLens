using Microsoft.EntityFrameworkCore;
using Npgsql;
using ReviewLens.Infrastructure.Database;

namespace ReviewLens.IntegrationTests.TestSupport;

[CollectionDefinition(Name)]
public sealed class PostgresCollection : ICollectionFixture<PostgresDatabaseFixture>
{
    public const string Name = "PostgreSQL";
}

/// <summary>每次測試執行時重建 reviewlens_test 資料庫並套用 Migration；同一個 collection 的測試依序執行。</summary>
public sealed class PostgresDatabaseFixture : IAsyncLifetime
{
    public async Task InitializeAsync()
    {
        if (!PostgresFactAttribute.Available)
        {
            return;
        }

        await using (var connection = new NpgsqlConnection(PostgresFactAttribute.MaintenanceConnectionString))
        {
            await connection.OpenAsync();
            await using var drop = new NpgsqlCommand("DROP DATABASE IF EXISTS reviewlens_test WITH (FORCE)", connection);
            await drop.ExecuteNonQueryAsync();
            await using var create = new NpgsqlCommand("CREATE DATABASE reviewlens_test", connection);
            await create.ExecuteNonQueryAsync();
        }

        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public Task DisposeAsync() => Task.CompletedTask;

    /// <summary>清空所有資料表，讓每個測試從乾淨的狀態開始。</summary>
    public async Task ResetAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.ExecuteSqlRawAsync("TRUNCATE code_reviews, knowledge_documents, knowledge_chunks");
    }

    public static ReviewLensDbContext CreateDbContext()
    {
        var builder = new NpgsqlDataSourceBuilder(PostgresFactAttribute.ConnectionString);
        builder.UseVector();
        var options = new DbContextOptionsBuilder<ReviewLensDbContext>()
            .UseNpgsql(builder.Build(), npgsql =>
            {
                npgsql.UseVector();
                npgsql.MigrationsHistoryTable("__ef_migrations_history");
            })
            .UseSnakeCaseNamingConvention()
            .Options;
        return new ReviewLensDbContext(options);
    }
}
