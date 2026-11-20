using Npgsql;

namespace ReviewLens.IntegrationTests.TestSupport;

/// <summary>
/// 需要 PostgreSQL（含 pgvector）的測試，使用獨立的 reviewlens_test 資料庫。
/// 偵測不到 PostgreSQL 時自動略過；CI 會設定環境變數 REVIEWLENS_TEST_POSTGRES，此時連不上就直接失敗，不會略過。
/// </summary>
public sealed class PostgresFactAttribute : FactAttribute
{
    private const string EnvironmentVariable = "REVIEWLENS_TEST_POSTGRES";

    /// <summary>測試資料庫的連線字串（資料庫名稱固定為 reviewlens_test，由 fixture 建立）。</summary>
    public static readonly string ConnectionString = new NpgsqlConnectionStringBuilder(
        Environment.GetEnvironmentVariable(EnvironmentVariable)
        ?? "Host=localhost;Port=5432;Username=reviewlens;Password=local_dev_password")
    {
        Database = "reviewlens_test",
        Timeout = 3,
    }.ConnectionString;

    /// <summary>連到同一台伺服器的預設資料庫，用來建立 / 刪除測試資料庫。</summary>
    public static readonly string MaintenanceConnectionString =
        new NpgsqlConnectionStringBuilder(ConnectionString) { Database = "reviewlens" }.ConnectionString;

    private static readonly Lazy<bool> IsAvailable = new(() =>
    {
        try
        {
            using var connection = new NpgsqlConnection(MaintenanceConnectionString);
            connection.Open();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    });

    public PostgresFactAttribute()
    {
        if (!IsAvailable.Value && Environment.GetEnvironmentVariable(EnvironmentVariable) is null)
        {
            Skip = "偵測不到 PostgreSQL（localhost:5432），略過。請先執行 docker compose up -d。";
        }
    }

    public static bool Available => IsAvailable.Value;
}
