using Fineage.Accounts;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Mobius <c>ClientSetTime</c> on enter-world and on game-minute ticks via <see cref="ZoneGameTime"/>.</summary>
public sealed class ClientSetTimeWireTests
{
    [Fact]
    public async Task Enter_burst_includes_client_set_time_with_clock_speed_six()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, entity) = await kit.EnterAsync();
        var self = EntityId.FromObjectId(entity.ObjectId, 1);
        var handoff = ZoneHandoffTestKit.HandoffStore(kit.Store, kit.World);
        var lobby = ZoneCharacterLobby.Create(kit.World, kit.Store, handoff, TimeProvider.System);
        var handler = new SessionLifecyclePacketHandler(
            handoff,
            kit.Store,
            lobby,
            kit.World,
            new EntityIdMap(),
            new NetPresenceHub(),
            () => kit.Now,
            _ => 0,
            (_, _, _, _) => Task.CompletedTask,
            _ => 0,
            ZoneTestAuth.Policy(),
            WorldStatePunishments.Gate(kit.Store));

        var snapshot = handler.CommitEnterSnapshot(session, self, entity);
        var frames = EnterEncoder.EncodeAndDispatch(snapshot);
        var timeFrame = Assert.Single(frames, f => f.Opcode == NetOpcode.ClientSetTime);
        var decoded = NetCodec.DecodeClientSetTime(timeFrame.Payload);
        Assert.Equal(6, decoded.ClockSpeed);
        var expected = kit.World.RunOnWorldThread(() => kit.World.BuildClientSetTimeNet(kit.Now.ToUnixTimeMilliseconds()));
        Assert.Equal(expected.GameMinutes, decoded.GameMinutes);
    }

    [Fact]
    public async Task Simulation_resyncs_client_set_time_when_the_game_minute_advances()
    {
        var refMs = 1_800_000_000_000L;
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, gameTime: new ZoneGameTime(refMs));
        kit.World.NetBridge = bridge;
        _ = await kit.EnterAsync();
        rec.Calls.Clear();

        kit.Now = DateTimeOffset.FromUnixTimeMilliseconds(refMs + ZoneGameTime.MillisPerIgDay / (24 * 60));
        kit.World.RunSimulationStep();

        var fanouts = rec.Of(nameof(IWorldEventPublisher.FanoutClientSetTime));
        Assert.NotEmpty(fanouts);
        var msg = (ClientSetTimeNetMsg)fanouts[0][1]!;
        Assert.Equal(6, msg.ClockSpeed);
        Assert.Equal(1, msg.GameMinutes);
    }

    [Theory]
    [InlineData(0L, 0)]
    [InlineData(1L, 1)]
    [InlineData(1439L, 1439)]
    [InlineData(1440L, 0)]
    [InlineData(3073L, 193)]
    public void Client_game_minutes_stay_inside_one_ig_day(long minutesSinceReference, int expected)
    {
        var refMs = 1_800_000_000_000L;
        var time = new ZoneGameTime(refMs);
        var now = refMs + minutesSinceReference * (ZoneGameTime.MillisPerIgDay / (24 * 60));
        Assert.Equal(expected, time.ClientGameMinutes(now));
    }
}
