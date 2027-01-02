namespace Fineage.Game.Verification;

public enum AccountVerificationPlayAccess
{
    Unrestricted,
    TrialWithSocialLimits,
    GatedUntilVerified,
}

public enum AccountVerificationRestrictedAction
{
    Trade,
    PrivateStore,
    Mail,
    GlobalShout,
}

public sealed record VerificationNotice(string Key, string Text);

public sealed record AccountVerificationDecision(
    AccountVerificationPlayAccess PlayAccess,
    bool BlocksSocialEconomy,
    VerificationNotice? Notice);

/// <summary>
/// Trial onboarding and verification gates for unverified accounts when enforcement is enabled.
/// </summary>
public static class AccountVerificationPolicy
{
    public static bool EnforcementEnabled => AccountVerificationSettings.RequireVerification;

    public static bool IsInTrialWindow(int characterLevel, long totalPlaytimeSeconds) =>
        characterLevel <= AccountVerificationSettings.TrialMaxLevel
        && totalPlaytimeSeconds <= AccountVerificationSettings.TrialMaxPlaytimeSeconds;

    public static bool IsPastTrialWindow(int characterLevel, long totalPlaytimeSeconds) =>
        characterLevel > AccountVerificationSettings.TrialMaxLevel
        || totalPlaytimeSeconds > AccountVerificationSettings.TrialMaxPlaytimeSeconds;

    public static AccountVerificationDecision Evaluate(
        int characterLevel,
        long totalPlaytimeSeconds,
        AccountVerificationSnapshot verification)
    {
        if (!EnforcementEnabled || verification.IsEffectivelyVerified)
        {
            return new AccountVerificationDecision(
                AccountVerificationPlayAccess.Unrestricted,
                BlocksSocialEconomy: false,
                Notice: null);
        }

        if (IsInTrialWindow(characterLevel, totalPlaytimeSeconds))
        {
            return new AccountVerificationDecision(
                AccountVerificationPlayAccess.TrialWithSocialLimits,
                BlocksSocialEconomy: true,
                Notice: null);
        }

        return new AccountVerificationDecision(
            AccountVerificationPlayAccess.GatedUntilVerified,
            BlocksSocialEconomy: true,
            Notice: VerificationRequiredNotice());
    }

    public static VerificationNotice? RefusalForAction(
        AccountVerificationRestrictedAction action,
        int characterLevel,
        long totalPlaytimeSeconds,
        AccountVerificationSnapshot verification)
    {
        if (verification.EconomyFrozen)
            return EconomyFrozenNotice(action);

        AccountVerificationDecision decision = Evaluate(characterLevel, totalPlaytimeSeconds, verification);
        if (!EnforcementEnabled || verification.IsEffectivelyVerified)
            return null;
        if (decision.PlayAccess == AccountVerificationPlayAccess.GatedUntilVerified)
            return VerificationRequiredNotice();
        if (!decision.BlocksSocialEconomy)
            return null;
        return action switch
        {
            AccountVerificationRestrictedAction.Trade => TrialRestrictedNotice(
                "account.verification.trial_trade",
                "Player trade is unavailable until your account is verified."),
            AccountVerificationRestrictedAction.PrivateStore => TrialRestrictedNotice(
                "account.verification.trial_store",
                "Private stores are unavailable until your account is verified."),
            AccountVerificationRestrictedAction.Mail => TrialRestrictedNotice(
                "account.verification.trial_mail",
                "Mail is unavailable until your account is verified."),
            AccountVerificationRestrictedAction.GlobalShout => TrialRestrictedNotice(
                "account.verification.trial_shout",
                "Shout chat is unavailable until your account is verified."),
            _ => null,
        };
    }

    static VerificationNotice VerificationRequiredNotice() =>
        new("account.verification.required", "Verify your account to continue playing.");

    static VerificationNotice TrialRestrictedNotice(string key, string text) => new(key, text);

    static VerificationNotice? EconomyFrozenNotice(AccountVerificationRestrictedAction action) =>
        action switch
        {
            AccountVerificationRestrictedAction.Trade => TrialRestrictedNotice(
                "account.antibot.economy_frozen_trade",
                "Trade is disabled while your account economy is frozen."),
            AccountVerificationRestrictedAction.PrivateStore => TrialRestrictedNotice(
                "account.antibot.economy_frozen_store",
                "Private stores are disabled while your account economy is frozen."),
            AccountVerificationRestrictedAction.Mail => TrialRestrictedNotice(
                "account.antibot.economy_frozen_mail",
                "Mail is disabled while your account economy is frozen."),
            AccountVerificationRestrictedAction.GlobalShout => null,
            _ => null,
        };
}