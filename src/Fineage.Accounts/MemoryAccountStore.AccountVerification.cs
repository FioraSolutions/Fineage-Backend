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