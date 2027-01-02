using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Motors;
using Fineage.QaBots.Navigation;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Xunit;

namespace Fineage.QaBots.Tests.Motors;

public sealed class QaHuntApproachStepTests
{
    [Fact]
    public void Mage_school_position_resolves_forward_geo_hop_not_only_distant_anchor()
    {
        var ctx = BuildCtx("ti_gremlins");
        var snap = Snapshot(-89064, 249976, -3568);
        bool ok = QaHuntApproach.TryResolveApproachMoveStep(
            ctx,
            snap,
            fightNpcTemplateId: null,
            out int stepX,
            out int stepY,
            out int _,
            out int anchorX,
            out int anchorY,
            out int _);
        Assert.True(ok);
        int hopDist = MotorGeometry.Distance2d(snap.X, snap.Y, stepX, stepY);
        int anchorDist = MotorGeometry.Distance2d(snap.X, snap.Y, anchorX, anchorY);
        Assert.InRange(hopDist, 1, 4000);
        Assert.True(hopDist <= anchorDist);
    }

    [Fact]
    public void Elven_village_position_resolves_forward_geo_hop_toward_forest()
    {
        var ctx = BuildCtx("elven_starting");
        var snap = Snapshot(44648, 47528, -2992);
        bool ok = QaHuntApproach.TryResolveApproachMoveStep(
            ctx,
            snap,
            fightNpcTemplateId: null,
            out int stepX,
            out int stepY,
            out int _,
            out int anchorX,
            out int anchorY,
            out int _);
        Assert.True(ok);
        int hopDist = MotorGeometry.Distance2d(snap.X, snap.Y, stepX, stepY);
        int anchorDist = MotorGeometry.Distance2d(snap.X, snap.Y, anchorX, anchorY);
        Assert.InRange(hopDist, 1, Math.Max(QaGeoNavigation.MaxClientMoveLeg2d, anchorDist));
        Assert.True(hopDist <= anchorDist);
        Assert.True(stepX != snap.X || stepY != snap.Y);
    }

    static QaBehaviorContext BuildCtx(string groundId)
    {
        var scenario = new QaScenario { Name = "hop", HuntingGroundId = groundId };
        var load = new LoadScenario { Name = "hop", BotCount = 1 };
        var bot = new FineageBotClient(load, 0, new BotStats(), new BotPeerDirectory());
        var channel = new QaActionChannel(bot, new QaTraceRingBuffer());
        return new QaBehaviorContext(scenario, bot, channel, new Random(1), new QaInventoryLedger());
    }

    static QaWorldSnapshot Snapshot(int x, int y, int z) =>
        new(
            1,
            x,
            y,
            z,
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
}