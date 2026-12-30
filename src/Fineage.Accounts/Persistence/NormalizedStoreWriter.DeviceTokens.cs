using Fineage.Game.Punishment;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreWriter
{
    public static bool UpsertDeviceToken(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        string deviceId,
        string? deviceName,
        byte[] tokenHash,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        DeviceTokenScope scope)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO account_device_tokens (
                account_id,
                device_id,
                device_name,
                token_hash,
                previous_token_hash,
                issued_at,
                expires_at,
                revoked_at,
                scope)
            VALUES (
                @account,
                @device,
                @name,
                @hash,
                NULL,
                @issued,
                @expires,
                NULL,
                @scope)
            ON CONFLICT (account_id, device_id) DO UPDATE SET
                device_name = COALESCE(EXCLUDED.device_name, account_device_tokens.device_name),
                token_hash = EXCLUDED.token_hash,
                previous_token_hash = NULL,
                issued_at = EXCLUDED.issued_at,
                expires_at = EXCLUDED.expires_at,
                revoked_at = NULL,
                scope = EXCLUDED.scope
            """;
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("device", deviceId);
        cmd.Parameters.AddWithValue("name", (object?)deviceName ?? DBNull.Value);
        cmd.Parameters.AddWithValue("hash", tokenHash);
        cmd.Parameters.AddWithValue("issued", issuedAt);
        cmd.Parameters.AddWithValue("expires", expiresAt);
        cmd.Parameters.AddWithValue("scope", DeviceTokenScopeRules.ToStorageValue(scope));
        cmd.ExecuteNonQuery();
        return true;
    }

    public static DeviceTokenRotateStatus TryRotateDeviceToken(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        string deviceId,
        byte[] presentedHash,
        byte[] newHash,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt,
        out DateTimeOffset expiresAtUtc)
    {
        expiresAtUtc = default;
        string loginAccount = AccountLoginNames.Require(account);

        if (TryRevokeOnReplay(conn, tx, loginAccount, deviceId, presentedHash))
            return DeviceTokenRotateStatus.ReplayRevoked;

        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            UPDATE account_device_tokens
            SET previous_token_hash = token_hash,
                token_hash = @new_hash,
                issued_at = @issued,
                expires_at = @expires
            WHERE account_id = @account
              AND device_id = @device
              AND scope = @game_scope
              AND revoked_at IS NULL
              AND expires_at > @now
              AND token_hash = @presented_hash
            RETURNING expires_at
            """;
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("device", deviceId);
        cmd.Parameters.AddWithValue("presented_hash", presentedHash);
        cmd.Parameters.AddWithValue("new_hash", newHash);
        cmd.Parameters.AddWithValue("issued", issuedAt);
        cmd.Parameters.AddWithValue("expires", expiresAt);
        cmd.Parameters.AddWithValue("now", issuedAt);
        cmd.Parameters.AddWithValue("game_scope", DeviceTokenScopeRules.GameValue);
        object? scalar = cmd.ExecuteScalar();
        if (scalar is DateTime dt)
        {
            expiresAtUtc = new DateTimeOffset(DateTime.SpecifyKind(dt, DateTimeKind.Utc));
            return DeviceTokenRotateStatus.Ok;
        }

        using var read = conn.CreateCommand();
        read.Transaction = tx;
        read.CommandText =
            """
            SELECT revoked_at IS NOT NULL AS revoked,
                   expires_at <= @now AS expired
            FROM account_device_tokens
            WHERE account_id = @account AND device_id = @device
            """;
        read.Parameters.AddWithValue("account", loginAccount);
        read.Parameters.AddWithValue("device", deviceId);
        read.Parameters.AddWithValue("now", issuedAt);
        using var reader = read.ExecuteReader();
        if (!reader.Read())
            return DeviceTokenRotateStatus.Invalid;
        if (reader.GetBoolean(0))
            return DeviceTokenRotateStatus.Revoked;
        if (reader.GetBoolean(1))
            return DeviceTokenRotateStatus.Expired;
        return DeviceTokenRotateStatus.Invalid;
    }

    static bool TryRevokeOnReplay(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        string deviceId,
        byte[] presentedHash)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            UPDATE account_device_tokens
            SET revoked_at = clock_timestamp()
            WHERE account_id = @account
              AND device_id = @device
              AND revoked_at IS NULL
              AND previous_token_hash IS NOT NULL
              AND previous_token_hash = @presented_hash
            """;
        cmd.Parameters.AddWithValue("account", account);
        cmd.Parameters.AddWithValue("device", deviceId);
        cmd.Parameters.AddWithValue("presented_hash", presentedHash);
        return cmd.ExecuteNonQuery() > 0;
    }

    public static bool RevokeDeviceToken(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        string deviceId,
        DateTimeOffset now)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            UPDATE account_device_tokens
            SET revoked_at = @now
            WHERE account_id = @account
              AND device_id = @device
              AND revoked_at IS NULL
            """;
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("device", deviceId);
        cmd.Parameters.AddWithValue("now", now);
        return cmd.ExecuteNonQuery() > 0;
    }

    public static int RevokeAllDeviceTokens(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        DateTimeOffset now)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            UPDATE account_device_tokens
            SET revoked_at = @now
            WHERE account_id = @account
              AND revoked_at IS NULL
            """;
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("now", now);
        return cmd.ExecuteNonQuery();
    }
}