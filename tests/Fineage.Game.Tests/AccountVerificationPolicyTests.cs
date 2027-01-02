using Fineage.Accounts;
using Fineage.Game.Verification;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AccountVerificationPolicyTests
{
    static readonly AccountVerificationSnapshot Verified = new(
        TelegramUserId: 42,
        PhoneHash: [1, 2, 3],
        VerifiedAt: DateTimeOffset.UtcNow,
        ReverifyRequired: false);

    [Fact]
    public void Disabled_enforcement_allows_all_play()
    {
        var decision = AccountVerificationPolicy.Evaluate(
            characterLevel: 40,
            totalPlaytimeSeconds: 99_999,
            verification: AccountVerificationSnapshot.Unverified);
        Assert.Equal(AccountVerificationPlayAccess.Unrestricted, decision.PlayAccess);
        Assert.False(decision.BlocksSocialEconomy);
    }

    [Fact]
    public void Trial_window_allows_play_with_social_limits_when_enforcement_on()
    {
        using var env = EnvScope.RequireVerification(true);
        var decision = AccountVerificationPolicy.Evaluate(10, 36_000, AccountVerificationSnapshot.Unverified);
        Assert.Equal(AccountVerificationPlayAccess.TrialWithSocialLimits, decision.PlayAccess);
        Assert.True(decision.BlocksSocialEconomy);
        Assert.Null(decision.Notice);
    }

    [Fact]
    public void Past_trial_by_level_gates_play()
    {
        using var env = EnvScope.RequireVerification(true);
        var decision = AccountVerificationPolicy.Evaluate(11, 0, AccountVerificationSnapshot.Unverified);
        Assert.Equal(AccountVerificationPlayAccess.GatedUntilVerified, decision.PlayAccess);
        Assert.NotNull(decision.Notice);
    }

    [Fact]
    public void Past_trial_by_playtime_gates_play()
    {
        using var env = EnvScope.RequireVerification(true);
        var decision = AccountVerificationPolicy.Evaluate(1, 36_001, AccountVerificationSnapshot.Unverified);
        Assert.Equal(AccountVerificationPlayAccess.GatedUntilVerified, decision.PlayAccess);
    }

    [Fact]
    public void Verified_account_unrestricted_when_enforcement_on()
    {
        using var env = EnvScope.RequireVerification(true);
        var decision = AccountVerificationPolicy.Evaluate(80, 200_000, Verified);
        Assert.Equal(AccountVerificationPlayAccess.Unrestricted, decision.PlayAccess);
    }

    [Fact]
    public void Trial_blocks_trade_and_shout_actions()
    {
        using var env = EnvScope.RequireVerification(true);
        Assert.NotNull(AccountVerificationPolicy.RefusalForAction(
            AccountVerificationRestrictedAction.Trade,
            5,
            1_000,
            AccountVerificationSnapshot.Unverified));
        Assert.NotNull(AccountVerificationPolicy.RefusalForAction(
            AccountVerificationRestrictedAction.GlobalShout,
            5,
            1_000,
            AccountVerificationSnapshot.Unverified));
    }

    [Fact]
    public void Economy_freeze_blocks_trade_even_when_verified()
    {
        var frozen = Verified with { EconomyFrozen = true };
        Assert.NotNull(AccountVerificationPolicy.RefusalForAction(
            AccountVerificationRestrictedAction.Trade,
            80,
            0,
            frozen));
    }

    sealed class EnvScope : IDisposable
    {
        readonly string? _prior;

        EnvScope(string? prior) => _prior = prior;

        public static EnvScope RequireVerification(bool enabled)
        {
            string? prior = Environment.GetEnvironmentVariable(AccountVerificationSettings.RequireVerificationVariable);
            Environment.SetEnvironmentVariable(
                AccountVerificationSettings.RequireVerificationVariable,
                enabled ? "true" : "false");
            return new EnvScope(prior);
        }

        public void Dispose() =>
            Environment.SetEnvironmentVariable(AccountVerificationSettings.RequireVerificationVariable, _prior);
    }
}