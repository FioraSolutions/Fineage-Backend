using Fineage.Game.Verification;
using Npgsql;

namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    public long GetTotalPlaytimeSeconds(string account)
    {
        if (string.IsNullOrWhiteSpace(account))
            return 0;

        using var conn = OpenReadConnection();
        var row = NormalizedStoreReader.TryLoadAccountVerification(conn, account);
        return row?.TotalPlaytimeSeconds ?? _inner.GetTotalPlaytimeSeconds(account);
    }

    public AccountVerificationState GetAccountVerificationState(string account)
    {
        if (string.IsNullOrWhiteSpace(account))
            return new AccountVerificationState(0, AccountVerificationSnapshot.Unverified);

        using var conn = OpenReadConnection();
        var row = NormalizedStoreReader.TryLoadAccountVerification(conn, account);
        return row == null
            ? _inner.GetAccountVerificationState(account)
            : NormalizedStoreReader.ToState(row);
    }

    public bool TrySetAccountVerification(
        string account,
        long? telegramUserId,
        byte[]? phoneHash,
        byte[]? phoneSalt,
        DateTimeOffset? verifiedAt,
        bool reverifyRequired)
    {
        bool previous = _inner.EmitSnapshots;
        _inner.EmitSnapshots = false;
        try
        {
            if (!_inner.TrySetAccountVerification(
                    account,
                    telegramUserId,
                    phoneHash,
                    phoneSalt,
                    verifiedAt,
                    reverifyRequired))
                return false;
        }
        finally
        {
            _inner.EmitSnapshots = previous;
        }

        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            if (!AccountExistsInDatabase(conn, tx, account))
            {
                tx.Rollback();
                return false;
            }

            _ = NormalizedStoreWriter.TryUpsertAccountVerification(
                conn,
                tx,
                account,
                telegramUserId,
                phoneHash,
                phoneSalt,
                verifiedAt,
                reverifyRequired);
            tx.Commit();
            return true;
        }
    }

    public bool TrySetAccountEconomyFrozen(string account, bool economyFrozen)
    {
        bool previous = _inner.EmitSnapshots;
        _inner.EmitSnapshots = false;
        try
        {
            if (!_inner.TrySetAccountEconomyFrozen(account, economyFrozen))
                return false;
        }
        finally
        {
            _inner.EmitSnapshots = previous;
        }

        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            if (!AccountExistsInDatabase(conn, tx, account))
            {
                tx.Rollback();
                return false;
            }

            if (!NormalizedStoreWriter.TrySetAccountEconomyFrozen(conn, tx, account, economyFrozen))
            {
                tx.Rollback();
                return false;
            }

            tx.Commit();
            return true;
        }
    }

    public bool TrySetAccountReverifyRequired(string account, bool reverifyRequired)
    {
        bool previous = _inner.EmitSnapshots;
        _inner.EmitSnapshots = false;
        try
        {
            if (!_inner.TrySetAccountReverifyRequired(account, reverifyRequired))
                return false;
        }
        finally
        {
            _inner.EmitSnapshots = previous;
        }

        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            using var tx = conn.BeginTransaction();
            if (!AccountExistsInDatabase(conn, tx, account))
            {
                tx.Rollback();
                return false;
            }

            if (!NormalizedStoreWriter.TrySetAccountReverifyRequired(conn, tx, account, reverifyRequired))
            {
                tx.Rollback();
                return false;
            }

            tx.Commit();
            return true;
        }
    }

    public IReadOnlyList<string> ListAccountsLinkedByVerification(string account) =>
        _inner.ListAccountsLinkedByVerification(account);

    public bool TryGetAccountByTelegramUserId(long telegramUserId, out string account)
    {
        if (_inner.TryGetAccountByTelegramUserId(telegramUserId, out account))
            return true;

        using var conn = OpenReadConnection();
        string? found = NormalizedStoreReader.TryFindAccountByTelegramUserId(conn, telegramUserId);
        if (found == null)
        {
            account = "";
            return false;
        }

        account = found;
        return true;
    }

    public bool TryGetAccountByNormalizedPhone(string normalizedPhone, PhoneVerificationHasher hasher, out string account)
    {
        if (_inner.TryGetAccountByNormalizedPhone(normalizedPhone, hasher, out account))
            return true;

        if (string.IsNullOrEmpty(normalizedPhone))
        {
            account = "";
            return false;
        }

        using var conn = OpenReadConnection();
        string? found = NormalizedStoreReader.TryFindAccountByNormalizedPhone(conn, normalizedPhone, hasher);
        if (found == null)
        {
            account = "";
            return false;
        }

        account = found;
        return true;
    }

    public bool TryGetAccountByPhoneHash(ReadOnlySpan<byte> phoneHash, out string account)
    {
        if (_inner.TryGetAccountByPhoneHash(phoneHash, out account))
            return true;

        if (phoneHash.Length == 0)
        {
            account = "";
            return false;
        }

        byte[] hash = phoneHash.ToArray();
        using var conn = OpenReadConnection();
        string? found = NormalizedStoreReader.TryFindAccountByPhoneHash(conn, hash);
        if (found == null)
        {
            account = "";
            return false;
        }

        account = found;
        return true;
    }

    public bool TrySetTotalPlaytimeSeconds(string account, long totalPlaytimeSeconds)
    {
        if (totalPlaytimeSeconds < 0)
            return false;

        bool previous = _inner.EmitSnapshots;
        _inner.EmitSnapshots = false;
        try
        {
            if (!_inner.TrySetTotalPlaytimeSeconds(account, totalPlaytimeSeconds))
                return false;
        }
        finally
        {
            _inner.EmitSnapshots = previous;
        }

        using (EnterPersist())
        {
            using var conn = OpenPgConnection();
            return NormalizedStoreWriter.TrySetTotalPlaytimeSeconds(conn, account, totalPlaytimeSeconds);
        }
    }

    static bool AccountExistsInDatabase(NpgsqlConnection conn, NpgsqlTransaction tx, string account)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT 1 FROM accounts WHERE lower(name) = lower(@name) LIMIT 1";
        cmd.Parameters.AddWithValue("name", account.Trim());
        return cmd.ExecuteScalar() != null;
    }
}