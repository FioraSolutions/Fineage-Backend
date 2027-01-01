using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class QaHuntApproachTests
{
    [Fact]
    public void Village_spawn_resolves_gremlin_hunt_anchor_not_stay_put()
    {
        var scenario = new QaScenario { Name = "ti", HuntingGroundId = "ti_gremlins" };
        var load = new LoadScenario { Name = "ti", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer());
        var ctx = new QaBehaviorContext(scenario, bot, channel, new Random(1), new QaInventoryLedger());
        var snap = new QaWorldSnapshot(
            1,
            -88936,
            249160,
            -3340,
            100,
            100,
            50,
            50,
            1,
            0,
            0,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, 1),
            [],
            DateTimeOffset.UtcNow);

        (int x, int y, int z) = QaHuntApproach.ResolveApproachAnchor(ctx, snap, 18342);

        Assert.InRange(x, -72000, -70000);
        Assert.InRange(y, 258000, 259000);
        Assert.NotEqual((snap.X, snap.Y, snap.Z), (x, y, z));
    }
}