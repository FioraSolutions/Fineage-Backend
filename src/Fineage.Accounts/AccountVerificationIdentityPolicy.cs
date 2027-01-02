using Fineage.Game.Punishment;
using Fineage.Game.Verification;

namespace Fineage.Accounts;

public enum AccountVerificationIdentityRefusal
{
    None,
    TelegramUsedByOtherAccount,
    PhoneUsedByOtherAccount,
    IdentityLinkedToBannedAccount,
    AlreadyVerifiedDifferentIdentity,
}

/// <summary>
/// Shared uniqueness and ban gates for Telegram phone verification binding.
/// </summary>
public static class AccountVerificationIdentityPolicy
{
    public static AccountVerificationIdentityRefusal CheckContactBinding(
        IAccountStore store,
        AccountBanGate bans,
        PhoneVerificationHasher hasher,
        long nowUnixMs,
        string account,
        long telegramUserId,
        string normalizedPhone,
        AccountVerificationSnapshot current)
    {
        if (store.TryGetAccountByTelegramUserId(telegramUserId, out string telegramOwner)
            && !AccountLoginNames.EqualsNormalized(telegramOwner, account))
        {
            if (bans.IsAccountLoginBanned(telegramOwner, nowUnixMs, out _))
                return AccountVerificationIdentityRefusal.IdentityLinkedToBannedAccount;
            return AccountVerificationIdentityRefusal.TelegramUsedByOtherAccount;
        }

        if (store.TryGetAccountByNormalizedPhone(normalizedPhone, hasher, out string phoneOwner)
            && !AccountLoginNames.EqualsNormalized(phoneOwner, account))
        {
            if (bans.IsAccountLoginBanned(phoneOwner, nowUnixMs, out _))
                return AccountVerificationIdentityRefusal.IdentityLinkedToBannedAccount;
            return AccountVerificationIdentityRefusal.PhoneUsedByOtherAccount;
        }

        if (IsIdentityBanned(store, bans, hasher, nowUnixMs, telegramUserId, normalizedPhone))
            return AccountVerificationIdentityRefusal.IdentityLinkedToBannedAccount;

        if (current.VerifiedAt != null
            && !current.ReverifyRequired
            && current.TelegramUserId is { } boundTelegram
            && boundTelegram != telegramUserId)
            return AccountVerificationIdentityRefusal.AlreadyVerifiedDifferentIdentity;

        return AccountVerificationIdentityRefusal.None;
    }

    static bool IsIdentityBanned(
        IAccountStore store,
        AccountBanGate bans,
        PhoneVerificationHasher hasher,
        long nowUnixMs,
        long telegramUserId,
        string normalizedPhone)
    {
        if (store.TryGetAccountByTelegramUserId(telegramUserId, out string telegramAccount))
        {
            if (bans.IsAccountLoginBanned(telegramAccount, nowUnixMs, out _))
                return true;
        }

        if (store.TryGetAccountByNormalizedPhone(normalizedPhone, hasher, out string phoneAccount)
            && bans.IsAccountLoginBanned(phoneAccount, nowUnixMs, out _))
            return true;

        return false;
    }
}