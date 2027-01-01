using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Motors;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Brain;

/// <summary>
/// Autonomous slices issue one pickup attempt per slice (LootMotor 2s budget vs 2s pickup wait).
/// Session blacklist on the shared <see cref="QaActionChannel.GroundLootIgnore"/> must span slices.
/// </summary>
public sealed class AutonomousProgressionSliceLootIntegrationTests
{
    [Fact]
    public async Task Two_autonomous_slices_blacklist_stubborn_loot_then_brain_picks_hunt()
    {
        const int itemId = 1_161_901;
        var time = new FakeTimeProvider();
        var scenario = new QaScenario
        {
            Name = "loot-slice-integration",
            BotCount = 1,
            HuntingGroundId = "ti_gremlins",
            TargetLevel = 6,
        };
        var load = new LoadScenario { Name = "loot-slice-integration", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory());
        SeedSelfAndDrop(bot, itemId, time);

        var ignore = new QaGroundLootIgnore();
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer(), ignore, time: time);
        var ctx = new QaBehaviorContext(scenario, bot, channel, new Random(3), new QaInventoryLedger())
        {
            RunTime = time,
        };
        var state = ctx.AutonomousState;
        var config = new QaAutonomousBrainConfig
        {
            PreferredHuntingGroundId = "ti_gremlins",
            TargetLevel = 6,
            ShotItemId = 1835,
            MinShotStack = 50,
        };

        for (int slice = 0; slice < 2; slice++)
        {
            Assert.Equal(itemId, channel.PickNearestLootTarget(350));
            ctx.AutonomousState.ActiveActionLabel = "loot";
            Assert.True(ignore.TryRegisterPickupSend(itemId, time, out _, -71384, 258304, -3104));
            ignore.CompletePickupWithoutGain(itemId, time, -71384, 258304, -3104);
            time.Advance(TimeSpan.FromSeconds(4));
        }

        Assert.Null(channel.PickNearestLootTarget(350));
        Assert.True(ignore.IsIgnored(itemId, time));

        QaWorldSnapshot snap = await channel.ObserveAsync(CancellationToken.None);
        var decision = QaAutonomousBrainPolicy.Decide(snap, config, state, requiredBuyAdena: 0, out _);
        Assert.True(
            decision.Mode is QaAutonomousBrainMode.Hunt or QaAutonomousBrainMode.NewbieSoulshotQuest,
            $"expected hunt progression after loot blacklist, got {decision.Mode} ({decision.Reason})");
    }

    static void SeedSelfAndDrop(FineageBotClient bot, int itemId, FakeTimeProvider time)
    {
        var at = time.GetUtcNow();
        const ulong self = 42;
        bot.ObservationLog.Record(
            NetOpcode.EntitySpawn,
            NetCodec.EncodeEntitySpawn(
                new EntitySpawnMsg
                {
                    EntityValue = self,
                    EntityGeneration = 1,
                    IsSelf = true,
                    Kind = EntityKindNet.Player,
                    X = -71384,
                    Y = 258304,
                    Z = -3104,
                    MaxHp = 100,
                    CurHp = 100,
                }),
            at);
        bot.ObservationLog.Record(
            NetOpcode.DropItem,
            NetCodec.EncodeDropItem(
                new DropItemNetMsg
                {
                    EntityValue = (ulong)itemId,
                    EntityGeneration = 1,
                    ItemId = 57,
                    X = -71384,
                    Y = 258304,
                    Z = -3104,
                }),
            at);
    }
}