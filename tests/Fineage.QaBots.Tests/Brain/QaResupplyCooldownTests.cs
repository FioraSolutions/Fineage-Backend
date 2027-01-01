using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Brain;

public sealed class QaResupplyCooldownTests
{
    [Fact]
    public void Brain_skips_buy_while_resupply_cooldown_active()
    {
        var time = new FakeTimeProvider();
        var config = new QaAutonomousBrainConfig
        {
            TargetLevel = 12,
            MerchantNpcTemplateId = 30004,
            BuyListId = 14,
            BuyItemId = 1835,
            MinShotStack = 50,
        };
        var state = new QaAutonomousBrainPolicyState
        {
            CurrentGroundId = "ti_gremlins",
            ResupplyBlockedUntil = time.GetUtcNow().AddMinutes(2),
        };
        var snap = new QaWorldSnapshot(
            1,
            0,
            0,
            0,
            400,
            400,
            50,
            50,
            5,
            0,
            100,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [new QaBagEntry(1, 1835, 5, -1, "")], 50_000, 5),
            [],
            DateTimeOffset.UtcNow);

        var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, requiredBuyAdena: 1600, out _);

        Assert.Equal(QaAutonomousBrainMode.Hunt, decision.Mode);
        Assert.Contains("resupply_cooldown", decision.Reason, StringComparison.Ordinal);
    }
}