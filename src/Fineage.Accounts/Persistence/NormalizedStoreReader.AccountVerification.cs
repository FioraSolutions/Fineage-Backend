using Fineage.Game.Verification;
using Npgsql;

namespace Fineage.Accounts;

static partial class NormalizedStoreReader
{
    public sealed record AccountVerificationRow(
        long TotalPlaytimeSeconds,
        long? TelegramUserId,
        byte[]? PhoneHash,
        DateTimeOffset? VerifiedAt,
        bool ReverifyRequired,
        bool EconomyFrozen);

    public static AccountVerificationRow? TryLoadAccountVerification(NpgsqlConnection conn, string account)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT a.total_playtime_seconds,
                   v.telegram_user_id,
                   v.phone_hash,
                   v.verified_at,
                   COALESCE(v.reverify_required, false),
                   COALESCE(v.economy_frozen, false)
            FROM accounts a
            LEFT JOIN account_verifications v ON lower(v.account_id) = lower(a.name)
            WHERE lower(a.name) = lower(@name)
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("name", account.Trim());
        using var reader = cmd.ExecuteReader();
        if (!reader.Read())
            return null;
        long playtime = reader.GetInt64(0);
        long? telegram = reader.IsDBNull(1) ? null : reader.GetInt64(1);
        byte[]? phoneHash = reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2);
        DateTimeOffset? verifiedAt = reader.IsDBNull(3) ? null : reader.GetFieldValue<DateTimeOffset>(3);
        bool reverify = reader.GetBoolean(4);
        bool economyFrozen = reader.GetBoolean(5);
        return new AccountVerificationRow(playtime, telegram, phoneHash, verifiedAt, reverify, economyFrozen);
    }

    public static string? TryFindAccountByTelegramUserId(NpgsqlConnection conn, long telegramUserId)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT account_id FROM account_verifications
            WHERE telegram_user_id = @telegram
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("telegram", telegramUserId);
        object? scalar = cmd.ExecuteScalar();
        return scalar is string name ? name : scalar as string;
    }

    public static string? TryFindAccountByNormalizedPhone(
        NpgsqlConnection conn,
        string normalizedPhone,
        PhoneVerificationHasher hasher)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT account_id, phone_hash, phone_salt
            FROM account_verifications
            WHERE phone_hash IS NOT NULL AND phone_salt IS NOT NULL
            """;
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            string name = reader.GetString(0);
            byte[] storedHash = reader.GetFieldValue<byte[]>(1);
            byte[] salt = reader.GetFieldValue<byte[]>(2);
            byte[] candidate = hasher.HashNormalizedPhone(normalizedPhone, salt);
            if (storedHash.Length == candidate.Length
                && PhoneVerificationHasher.HashEquals(storedHash, candidate))
                return name;
        }

        return null;
    }

    public static string? TryFindAccountByPhoneHash(NpgsqlConnection conn, byte[] phoneHash)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT account_id FROM account_verifications
            WHERE phone_hash = @hash
            LIMIT 1
            """;
        cmd.Parameters.AddWithValue("hash", phoneHash);
        object? scalar = cmd.ExecuteScalar();
        return scalar is string name ? name : scalar as string;
    }

    public static AccountVerificationState ToState(AccountVerificationRow row) =>
        new(
            Math.Max(0, row.TotalPlaytimeSeconds),
            new AccountVerificationSnapshot(
                row.TelegramUserId,
                row.PhoneHash,
                row.VerifiedAt,
                row.ReverifyRequired,
                row.EconomyFrozen));
}