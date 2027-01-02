using Fineage.Game.Punishment;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreWriter
{
    public static bool TryUpsertAccountVerification(
        NpgsqlConnection conn,
        NpgsqlTransaction tx,
        string account,
        long? telegramUserId,
        byte[]? phoneHash,
        byte[]? phoneSalt,
        DateTimeOffset? verifiedAt,
        bool reverifyRequired)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO account_verifications (
                account_id, telegram_user_id, phone_hash, phone_salt, verified_at, reverify_required, economy_frozen)
            VALUES (@account, @telegram, @hash, @salt, @verified_at, @reverify, false)
            ON CONFLICT (account_id) DO UPDATE SET
                telegram_user_id = EXCLUDED.telegram_user_id,
                phone_hash = EXCLUDED.phone_hash,
                phone_salt = EXCLUDED.phone_salt,
                verified_at = EXCLUDED.verified_at,
                reverify_required = EXCLUDED.reverify_required
            """;
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("telegram", (object?)telegramUserId ?? DBNull.Value);
        cmd.Parameters.AddWithValue("hash", (object?)phoneHash ?? DBNull.Value);
        cmd.Parameters.AddWithValue("salt", (object?)phoneSalt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("verified_at", (object?)verifiedAt ?? DBNull.Value);
        cmd.Parameters.AddWithValue("reverify", reverifyRequired);
        return cmd.ExecuteNonQuery() > 0;
    }

    public static bool TrySetTotalPlaytimeSeconds(
        NpgsqlConnection conn,
        string account,
        long totalPlaytimeSeconds)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            UPDATE accounts SET total_playtime_seconds = @seconds
            WHERE lower(name) = lower(@name)
            """;
        cmd.Parameters.AddWithValue("seconds", totalPlaytimeSeconds);
        cmd.Parameters.AddWithValue("name", loginAccount);
        return cmd.ExecuteNonQuery() == 1;
    }

    public static bool TrySetAccountEconomyFrozen(NpgsqlConnection conn, NpgsqlTransaction? tx, string account, bool frozen)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using var cmd = conn.CreateCommand();
        if (tx != null)
            cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO account_verifications (account_id, economy_frozen)
            VALUES (@account, @frozen)
            ON CONFLICT (account_id) DO UPDATE SET economy_frozen = EXCLUDED.economy_frozen
            """;
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("frozen", frozen);
        return cmd.ExecuteNonQuery() > 0;
    }

    public static bool TrySetAccountReverifyRequired(NpgsqlConnection conn, NpgsqlTransaction? tx, string account, bool required)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using var cmd = conn.CreateCommand();
        if (tx != null)
            cmd.Transaction = tx;
        cmd.CommandText =
            """
            INSERT INTO account_verifications (account_id, reverify_required)
            VALUES (@account, @required)
            ON CONFLICT (account_id) DO UPDATE SET reverify_required = EXCLUDED.reverify_required
            """;
        cmd.Parameters.AddWithValue("account", loginAccount);
        cmd.Parameters.AddWithValue("required", required);
        return cmd.ExecuteNonQuery() > 0;
    }
}