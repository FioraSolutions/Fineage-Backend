using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreReader
{
    /// <summary>Read-only; does not rotate or revoke.</summary>
    public static DeviceTokenValidateStatus TryValidateWebDeviceToken(
        NpgsqlConnection conn,
        string deviceId,
        byte[] presentedHash,
        DateTimeOffset now,
        out string account)
    {
        account = "";
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT account_id
            FROM account_device_tokens
            WHERE device_id = @device
              AND scope = @web_scope
              AND revoked_at IS NULL
              AND expires_at > @now
              AND token_hash = @hash
            """;
        cmd.Parameters.AddWithValue("device", deviceId);
        cmd.Parameters.AddWithValue("web_scope", DeviceTokenScopeRules.WebValue);
        cmd.Parameters.AddWithValue("now", now);
        cmd.Parameters.AddWithValue("hash", presentedHash);
        object? scalar = cmd.ExecuteScalar();
        if (scalar is not string loginAccount)
            return DeviceTokenValidateStatus.Invalid;
        account = loginAccount;
        return DeviceTokenValidateStatus.Valid;
    }
}