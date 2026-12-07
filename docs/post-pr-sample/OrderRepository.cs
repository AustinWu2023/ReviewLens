using System.Data.Common;

namespace Shop;

// ReviewLens --post-pr 的測試範例（測試完成後關閉 PR，不會合併）。
public sealed class OrderRepository(DbConnection connection)
{
    public async void Delete(string name)
    {
        using DbCommand command = connection.CreateCommand();
        command.CommandText = "DELETE FROM Orders WHERE Name = '" + name + "'";
        await command.ExecuteNonQueryAsync();
    }
}
