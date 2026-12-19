using Npgsql;

namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    public bool UpsertDeviceToken(
        string account,
        string deviceId,
        string? deviceName,
        byte[] tokenHash,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt)
    {
        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            using var tx = conn.BeginTransaction();
            NormalizedStoreWriter.UpsertDeviceToken(conn, tx, account, deviceId, deviceName, tokenHash, issuedAt, expiresAt);
            tx.Commit();
            return true;
        }
    }

    public DeviceTokenRotateStatus TryRotateDeviceToken(
        string account,
        string deviceId,
        byte[] presentedHash,
        byte[] newHash,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        out DateTimeOffset expiresAtUtc)
    {
        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            using var tx = conn.BeginTransaction();
            var status = NormalizedStoreWriter.TryRotateDeviceToken(
                conn,
                tx,
                account,
                deviceId,
                presentedHash,
                newHash,
                issuedAt,
                expiresAt,
                out expiresAtUtc);
            tx.Commit();
            return status;
        }
    }

    public bool RevokeDeviceToken(string account, string deviceId, DateTimeOffset now)
    {
        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            using var tx = conn.BeginTransaction();
            bool ok = NormalizedStoreWriter.RevokeDeviceToken(conn, tx, account, deviceId, now);
            tx.Commit();
            return ok;
        }
    }

    public int RevokeAllDeviceTokens(string account, DateTimeOffset now)
    {
        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            using var tx = conn.BeginTransaction();
            int count = NormalizedStoreWriter.RevokeAllDeviceTokens(conn, tx, account, now);
            tx.Commit();
            return count;
        }
    }
}