using System.Text.Json.Serialization;
using Fineage.Game.Verification;

namespace Fineage.Accounts;

public sealed record AccountVerificationTrialRestrictions(
    bool Active,
    bool BlocksSocialEconomy,
    int TrialMaxLevel,
    long TrialMaxPlaytimeSeconds);

public sealed record AccountVerificationPublicStatus(
    bool Verified,
    bool ReverifyRequired,
    bool EconomyFrozen,
    AccountVerificationTrialRestrictions TrialRestrictions,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? TelegramDeepLink = null)
{
    public static AccountVerificationPublicStatus FromState(
        AccountVerificationState state,
        int highestCharacterLevel,
        string? telegramDeepLink = null)
    {
        AccountVerificationSnapshot verification = state.Verification;
        AccountVerificationDecision decision = AccountVerificationPolicy.Evaluate(
            highestCharacterLevel,
            state.TotalPlaytimeSeconds,
            verification);
        bool trialActive = decision.PlayAccess == AccountVerificationPlayAccess.TrialWithSocialLimits;
        var trial = new AccountVerificationTrialRestrictions(
            Active: trialActive,
            BlocksSocialEconomy: decision.BlocksSocialEconomy,
            TrialMaxLevel: AccountVerificationSettings.TrialMaxLevel,
            TrialMaxPlaytimeSeconds: AccountVerificationSettings.TrialMaxPlaytimeSeconds);
        return new AccountVerificationPublicStatus(
            verification.IsEffectivelyVerified,
            verification.ReverifyRequired,
            verification.EconomyFrozen,
            trial,
            telegramDeepLink);
    }
}