using Npgsql;

namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    public int GetLastServerId(string account)
    {
        if (string.IsNullOrWhiteSpace(account))
            return 0;

        using (var conn = OpenReadConnection())
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                SELECT last_server_id FROM accounts
                WHERE lower(name) = lower(@name)
                LIMIT 1
                """;
            cmd.Parameters.AddWithValue("name", account.Trim());
            object? value = cmd.ExecuteScalar();
            if (value is int id)
                return Math.Max(0, id);
        }

        return _inner.GetLastServerId(account);
    }

    public bool TrySetLastServerId(string account, int serverId)
    {
        if (string.IsNullOrWhiteSpace(account) || serverId < 0)
            return false;

        bool previous = _inner.EmitSnapshots;
        _inner.EmitSnapshots = false;
        try
        {
            _inner.TrySetLastServerId(account, serverId);
        }
        finally
        {
            _inner.EmitSnapshots = previous;
        }

        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                UPDATE accounts SET last_server_id = @serverId
                WHERE lower(name) = lower(@name)
                """;
            cmd.Parameters.AddWithValue("serverId", serverId);
            cmd.Parameters.AddWithValue("name", account.Trim());
            return cmd.ExecuteNonQuery() > 0;
        }
    }
}