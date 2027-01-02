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
            row.Verification = new AccountVerificationDto
            {
                TelegramUserId = telegramUserId,
                PhoneHash = phoneHash?.ToArray(),
                PhoneSalt = phoneSalt?.ToArray(),
                VerifiedAt = verifiedAt,
                ReverifyRequired = reverifyRequired,
            };
            Save();
            return true;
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
            dto.ReverifyRequired);
    }
}