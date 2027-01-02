using Fineage.Accounts;
using Fineage.Game.Verification;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AntiBotEconomyFreezeZoneTests
{
    [Fact]
    public async Task Frozen_account_blocks_trade_through_shared_verification_policy()
    {
        var bench = new WorldBench(LoadTestCombatSettings.Disabled);
        _ = await bench.EnterAsync(account: "trader", name: "Trader");
        Assert.True(bench.Store.TrySetAccountEconomyFrozen("trader", true));
        AccountVerificationState state = bench.Store.GetAccountVerificationState("trader");
        Assert.NotNull(AccountVerificationPolicy.RefusalForAction(
            AccountVerificationRestrictedAction.Trade,
            characterLevel: 10,
            state.TotalPlaytimeSeconds,
            state.Verification));
    }
}