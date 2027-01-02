using Fineage.Game.Punishment;
using Fineage.Game.Verification;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    public long GetTotalPlaytimeSeconds(string account)
    {
        using (EnterStore())
        {
            var row = FindAccount(account);
            return row == null ? 0 : Math.Max(0, row.TotalPlaytimeSeconds);
        }
    }

    public AccountVerificationState GetAccountVerificationState(string account)
    {
        using (EnterStore())
        {
            var row = FindAccount(account);
            if (row == null)
                return new AccountVerificationState(0, AccountVerificationSnapshot.Unverified);
            return new AccountVerificationState(
                Math.Max(0, row.TotalPlaytimeSeconds),
                ToSnapshot(row.Verification));
        }
    }

    public bool TrySetAccountVerification(
        string account,
        long? telegramUserId,
        byte[]? phoneHash,
        byte[]? phoneSalt,
        DateTimeOffset? verifiedAt,
        bool reverifyRequired)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            var row = FindAccount(loginAccount);
            if (row == null)
                return false;
            AccountVerificationDto next = row.Verification ?? new AccountVerificationDto();
            next.TelegramUserId = telegramUserId;
            next.PhoneHash = phoneHash?.ToArray();
            next.PhoneSalt = phoneSalt?.ToArray();
            next.VerifiedAt = verifiedAt;
            next.ReverifyRequired = reverifyRequired;
            row.Verification = next;
            Save();
            return true;
        }
    }

    public bool TrySetAccountEconomyFrozen(string account, bool economyFrozen)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            var row = FindAccount(loginAccount);
            if (row == null)
                return false;
            AccountVerificationDto next = row.Verification ?? new AccountVerificationDto();
            next.EconomyFrozen = economyFrozen;
            row.Verification = next;
            Save();
            return true;
        }
    }

    public bool TrySetAccountReverifyRequired(string account, bool reverifyRequired)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            var row = FindAccount(loginAccount);
            if (row == null)
                return false;
            AccountVerificationDto next = row.Verification ?? new AccountVerificationDto();
            next.ReverifyRequired = reverifyRequired;
            row.Verification = next;
            Save();
            return true;
        }
    }

    public bool TryGetAccountByTelegramUserId(long telegramUserId, out string account)
    {
        using (EnterStore())
        {
            foreach (AccountDto row in _data.Accounts)
            {
                if (row.Verification?.TelegramUserId == telegramUserId)
                {
                    account = row.Name;
                    return true;
                }
            }
        }

        account = "";
        return false;
    }

    public bool TryGetAccountByNormalizedPhone(string normalizedPhone, PhoneVerificationHasher hasher, out string account)
    {
        account = "";
        if (string.IsNullOrEmpty(normalizedPhone))
            return false;

        using (EnterStore())
        {
            foreach (AccountDto row in _data.Accounts)
            {
                AccountVerificationDto? dto = row.Verification;
                byte[]? storedHash = dto?.PhoneHash;
                byte[]? salt = dto?.PhoneSalt;
                if (storedHash == null || salt == null || salt.Length == 0)
                    continue;
                byte[] candidate = hasher.HashNormalizedPhone(normalizedPhone, salt);
                if (storedHash.Length == candidate.Length
                    && PhoneVerificationHasher.HashEquals(storedHash, candidate))
                {
                    account = row.Name;
                    return true;
                }
            }
        }

        return false;
    }

    public bool TryGetAccountByPhoneHash(ReadOnlySpan<byte> phoneHash, out string account)
    {
        if (phoneHash.Length == 0)
        {
            account = "";
            return false;
        }

        using (EnterStore())
        {
            foreach (AccountDto row in _data.Accounts)
            {
                byte[]? stored = row.Verification?.PhoneHash;
                if (stored == null || stored.Length != phoneHash.Length)
                    continue;
                if (PhoneVerificationHasher.HashEquals(stored, phoneHash))
                {
                    account = row.Name;
                    return true;
                }
            }
        }

        account = "";
        return false;
    }

    public IReadOnlyList<string> ListAccountsLinkedByVerification(string account)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            var seed = FindAccount(loginAccount);
            if (seed == null)
                return [];
            var candidates = new List<(string, AccountVerificationSnapshot)>(_data.Accounts.Count);
            foreach (AccountDto row in _data.Accounts)
                candidates.Add((row.Name, ToSnapshot(row.Verification)));
            return AccountVerificationLinks.FromCandidates(
                loginAccount,
                ToSnapshot(seed.Verification),
                candidates);
        }
    }

    public bool TrySetTotalPlaytimeSeconds(string account, long totalPlaytimeSeconds)
    {
        if (totalPlaytimeSeconds < 0)
            return false;
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            var row = FindAccount(loginAccount);
            if (row == null)
                return false;
            row.TotalPlaytimeSeconds = totalPlaytimeSeconds;
            Save();
            return true;
        }
    }

    static AccountVerificationSnapshot ToSnapshot(AccountVerificationDto? dto)
    {
        if (dto == null)
            return AccountVerificationSnapshot.Unverified;
        return new AccountVerificationSnapshot(
            dto.TelegramUserId,
            dto.PhoneHash,
            dto.VerifiedAt,
            dto.ReverifyRequired,
            dto.EconomyFrozen);
    }
}