using Fineage.Game.AntiBot;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class BotSuspicionZoneWiringTests
{
    [Fact]
    public void Zone_exposes_read_only_flagged_snapshot_query()
    {
        var hub = new BotSuspicionTelemetryHub();
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.UseBotSuspicionTelemetry(hub);

        long t = 8_000_000;
        var session = new ZoneSession();
        session.Bind(9101, "wire-test", "WireTest", classId: 0);
        session.ClientIpKey = "v4:10.0.0.1";
        session.ClientSubnetKey = "v4net:10.0.0.0";

        world.RunOnWorldThread(() =>
        {
            hub.OnSessionEnter(new BotSuspicionSessionContext(
                session.ObjectId, session.Account, session.ClientIpKey, session.ClientSubnetKey), t);
            for (int i = 0; i < 16; i++)
            {
                t += 1200;
                hub.RecordAction(new BotSuspicionSessionContext(
                    session.ObjectId, session.Account, session.ClientIpKey, session.ClientSubnetKey),
                    BotSuspicionActionKind.Attack,
                    t);
            }
        });

        IReadOnlyList<BotSuspicionSnapshot> viaWorld = world.GetBotSuspicionFlaggedSnapshots(20, 5);
        Assert.NotEmpty(viaWorld);
        Assert.Equal(9101, viaWorld[0].CharacterObjectId);

        world.RunOnWorldThread(() => hub.OnSessionLeave(session.ObjectId));
        Assert.Empty(world.GetBotSuspicionFlaggedSnapshots(20, 5));
    }
}