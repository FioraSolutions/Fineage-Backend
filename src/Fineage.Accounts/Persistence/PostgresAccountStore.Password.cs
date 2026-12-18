using Npgsql;

namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    public bool TryUpdateAccountPassword(string account, string passwordHash, string passwordSalt, int iterations)
    {
        if (string.IsNullOrWhiteSpace(account) || string.IsNullOrEmpty(passwordHash))
            return false;

        bool previous = _inner.EmitSnapshots;
        _inner.EmitSnapshots = false;
        try
        {
            if (!_inner.TryUpdateAccountPassword(account, passwordHash, passwordSalt, iterations))
                return false;
        }
        finally
        {
            _inner.EmitSnapshots = previous;
        }

        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            using var tx = conn.BeginTransaction();
            using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            cmd.CommandText =
                """
                UPDATE accounts
                SET password_hash = @hash,
                    password_salt = @salt,
                    iterations = @iter
                WHERE lower(name) = lower(@name)
                """;
            cmd.Parameters.AddWithValue("hash", passwordHash);
            cmd.Parameters.AddWithValue("salt", passwordSalt ?? "");
            cmd.Parameters.AddWithValue("iter", iterations);
            cmd.Parameters.AddWithValue("name", account.Trim());
            if (cmd.ExecuteNonQuery() == 0)
            {
                tx.Rollback();
                return false;
            }

            NormalizedStoreWriter.RevokeAllDeviceTokens(conn, tx, account, DateTimeOffset.UtcNow);
            tx.Commit();
            return true;
        }
    }
}