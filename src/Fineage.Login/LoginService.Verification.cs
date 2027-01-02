using Fineage.Accounts;
using Fineage.Game.Verification;
using Fineage.Login.Verification;
using Fineage.Net.Host;

namespace Fineage.Login;

public sealed partial class LoginService
{
    public LoginResult<AccountVerificationPublicStatus> VerificationStart(
        string? authorizationHeader,
        string? deviceId,
        string? claimedAccount,
        LoginHttpVerification verification)
    {
        if (!TryAuthorizeCabinet(authorizationHeader, deviceId, claimedAccount, out string account, out LoginResult<AccountVerificationPublicStatus>? denied))
            return denied!;

        if (!verification.PlayerApiEnabled)
            return LoginResult<AccountVerificationPublicStatus>.Fail("verification_disabled", "Account verification is not configured.");

        string token = verification.LinkTokens.Issue(account, TelegramVerificationSettings.LinkTokenTtl);
        string deepLink = $"https://t.me/{verification.BotUsername}?start={token}";
        AccountVerificationPublicStatus status = BuildVerificationStatus(account, deepLink);
        return LoginResult<AccountVerificationPublicStatus>.Success(status);
    }

    public LoginResult<AccountVerificationPublicStatus> VerificationStatus(
        string? authorizationHeader,
        string? deviceId,
        string? claimedAccount)
    {
        if (!TryAuthorizeCabinet(authorizationHeader, deviceId, claimedAccount, out string account, out LoginResult<AccountVerificationPublicStatus>? denied))
            return denied!;

        return LoginResult<AccountVerificationPublicStatus>.Success(BuildVerificationStatus(account, telegramDeepLink: null));
    }

    AccountVerificationPublicStatus BuildVerificationStatus(string account, string? telegramDeepLink)
    {
        AccountVerificationState state = _store.GetAccountVerificationState(account);
        int highestLevel = 1;
        foreach (CharacterRecord character in _store.ListCharactersReadOnly(account))
        {
            if (character.Level > highestLevel)
                highestLevel = character.Level;
        }

        return AccountVerificationPublicStatus.FromState(state, highestLevel, telegramDeepLink);
    }
}