using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Perception;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Perception;

public sealed class BotPerceptionProjectorTests
{
    [Fact]
    public void Snapshot_caps_npc_mob_and_failure_lists()
    {
        var scenario = new QaScenario
        {
            Name = "perception-test",
            Seed = 1,
            HuntingGroundId = "ti_gremlins",
        };
        var load = new LoadScenario
        {
            Name = "perception-test",
            BotCount = 1,
            SpawnX = -71338,
            SpawnY = 258271,
            SpawnZ = -3104,
        };
        var bot = new FineageBotClient(load, 0, new BotStats { BotId = 0 }, new BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer());
        var ctx = new QaBehaviorContext(scenario, bot, channel, new Random(1), new QaInventoryLedger())
        {
            RunId = "run-1",
        };
        var snap = new QaWorldSnapshot(
            1,
            -71338,
            258271,
            -3104,
            80,
            100,
            40,
            50,
            4,
            0,
            1000,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 120, 4),
            [],
            DateTimeOffset.UtcNow);

        for (int i = 0; i < 8; i++)
            ctx.HighSignal.Record("reject", $"code_{i}", $"192.168.0.{i} fail", DateTimeOffset.UtcNow);

        BotPerceptionSnapshot perception = BotPerceptionProjector.Project(ctx, snap, "test");

        Assert.True(perception.Npcs.Count <= 5);
        Assert.True(perception.Mobs.Count <= 5);
        Assert.True(perception.Failures.Count <= 5);
        Assert.True(perception.Grounds.Count <= 5);
        Assert.DoesNotContain("192.168", System.Text.Json.JsonSerializer.Serialize(perception));
    }
}