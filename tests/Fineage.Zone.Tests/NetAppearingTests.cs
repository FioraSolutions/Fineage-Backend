using System.Diagnostics.Metrics;
using System.Reflection;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol.Telemetry;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetAppearingTests
{
    const int X = 49_000, Y = 50_000, Z = -3000;
    const int Tele1X = X + 30, Tele1Y = Y + 10;
    const int Tele2X = X + 60, Tele2Y = Y + 20;

    static CancellationToken Ct => CancellationToken.None;

    static List<UserInfoNetMsg> UserInfos(IEnumerable<PacketEnvelope> frames) =>
        frames.Where(f => f.Opcode == NetOpcode.UserInfo).Select(f => NetCodec.DecodeUserInfo(f.Payload)).ToList();

    static Task SendAppearingAsync(NetZoneSession session, byte[]? payload = null) =>
        session.SendAsync(NetOpcode.Appearing, payload ?? NetCodec.EncodeAppearing(), Ct);

    static async Task<(NetMoveVisibilityRig Rig, NetMoveVisibilityRig.Player Mover, NetMoveVisibilityRig.Player Watcher)> PairAsync()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        var mover = await rig.JoinAsync(X, Y, Z);
        var watcher = await rig.JoinAsync(X + 250, Y, Z);
        await mover.DrainAsync();
        await watcher.DrainAsync();
        return (rig, mover, watcher);
    }

    [Fact]
    public async Task Appearing_after_teleport_sends_UserInfo_only_to_owner_with_server_position()
    {
        var (rig, mover, watcher) = await PairAsync();
        await using var _ = rig;

        rig.World.RunOnWorldThread(() =>
        {
            rig.World.TeleportPlayer(mover.Entity.Session!, Tele1X, Tele1Y, Z);
            return 0;
        });
        await mover.DrainAsync();
        await watcher.DrainAsync();

        await SendAppearingAsync(mover.Net);
        var selfFrames = await mover.DrainAsync();
        var watcherFrames = await watcher.DrainAsync();

        var self = Assert.Single(UserInfos(selfFrames));
        Assert.Equal(Tele1X, self.X);
        Assert.Equal(Tele1Y, self.Y);
        Assert.Equal(Z, self.Z);
        Assert.Empty(UserInfos(watcherFrames));
    }

    [Fact]
    public async Task Non_empty_Appearing_payload_is_handler_error()
    {
        var (rig, mover, _) = await PairAsync();
        await using var _ = rig;

        await mover.Net.SendAsync(NetOpcode.Appearing, [0xFF], Ct);
        var reject = await mover.Net.ExpectAsync(NetOpcode.Reject, Ct);
        Assert.Equal("handler_error", NetCodec.DecodeReject(reject.Payload).Code);
    }

    [Fact]
    public async Task Two_quick_teleports_both_Appearing_replies_reflect_last_position()
    {
        var (rig, mover, _) = await PairAsync();
        await using var _ = rig;

        rig.World.RunOnWorldThread(() =>
        {
            rig.World.TeleportPlayer(mover.Entity.Session!, Tele1X, Tele1Y, Z);
            return 0;
        });
        await mover.DrainAsync();
        await SendAppearingAsync(mover.Net);
        var first = Assert.Single(UserInfos(await mover.DrainAsync()));
        Assert.Equal(Tele1X, first.X);

        rig.World.RunOnWorldThread(() =>
        {
            rig.World.TeleportPlayer(mover.Entity.Session!, Tele2X, Tele2Y, Z);
            return 0;
        });
        await mover.DrainAsync();
        await SendAppearingAsync(mover.Net);
        var second = Assert.Single(UserInfos(await mover.DrainAsync()));
        Assert.Equal(Tele2X, second.X);
        Assert.Equal(Tele2Y, second.Y);
    }

    [Fact]
    public async Task Appearing_before_enter_world_is_protocol_state_rejected()
    {
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        await session.HelloAsync(Ct);
        var ticket = session.Ticket("preappear", "Pre", () => DateTimeOffset.UtcNow);
        await session.AuthWithTicketAsync("preappear", ticket.Token, Ct);

        string code = await session.RefusalCodeAsync(NetOpcode.Appearing, NetCodec.EncodeAppearing(), Ct);
        Assert.Equal("protocol_state", code);
    }

    [Fact]
    public async Task Dead_player_in_world_still_gets_UserInfo_from_Appearing()
    {
        var (rig, mover, _) = await PairAsync();
        await using var _ = rig;

        rig.World.RunOnWorldThread(() =>
        {
            mover.Entity.CurHp = 0;
            return 0;
        });

        await SendAppearingAsync(mover.Net);
        var info = Assert.Single(UserInfos(await mover.DrainAsync()));
        Assert.Equal(0, info.CurHp);
        Assert.Equal(mover.Entity.X, info.X);
    }

    [Fact]
    public async Task Appearing_after_Relocate_clears_pending_and_stops_toggle()
    {
        const int SilentMove = 221;
        var (rig, mover, _) = await PairAsync();
        await using var _ = rig;
        var relocate = typeof(ZoneWorld).GetMethod("Relocate", BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(relocate);

        rig.World.RunOnWorldThread(() =>
        {
            mover.Entity.KnownSkills[SilentMove] = 1;
            Assert.Null(rig.World.TrySkillUseAsync(mover.Entity.Session!, SilentMove, 0, Ct).GetAwaiter().GetResult());
            Assert.Contains(mover.Entity.Abnormals, a => a.Id == SilentMove);
            relocate.Invoke(rig.World,
                [mover.Entity, Tele1X, Tele1Y, Z, (int?)null, true, (int?)null, true]);
            Assert.True(mover.Entity.ClientTeleportPending);
            return 0;
        });

        await SendAppearingAsync(mover.Net);
        await mover.DrainAsync();
        rig.World.RunOnWorldThread(() =>
        {
            Assert.False(mover.Entity.ClientTeleportPending);
            Assert.DoesNotContain(mover.Entity.Abnormals, a => a.Id == SilentMove);
            return 0;
        });
    }

    [Fact]
    public async Task Appearing_burst_above_cap_is_dropped_counted_and_keeps_connection()
    {
        long limited = 0;
        using var meterListener = new MeterListener();
        meterListener.InstrumentPublished = (instrument, listener) =>
        {
            if (instrument.Meter.Name == FineageTelemetry.MeterName
                && instrument.Name == "fineage.appearing.rate_limited")
                listener.EnableMeasurementEvents(instrument);
        };
        meterListener.SetMeasurementEventCallback<long>((_, measurement, _, _) => limited += measurement);
        meterListener.Start();

        var (rig, mover, _) = await PairAsync();
        await using var _ = rig;

        for (int i = 0; i < 12; i++)
            await SendAppearingAsync(mover.Net);

        var frames = await mover.DrainAsync(400);
        int userInfos = UserInfos(frames).Count;
        Assert.InRange(userInfos, 1, AppearingRateGate.DefaultMaxPerWindow);
        Assert.False(mover.Net.TransportClosed);
        Assert.True(limited >= 1);
    }
}