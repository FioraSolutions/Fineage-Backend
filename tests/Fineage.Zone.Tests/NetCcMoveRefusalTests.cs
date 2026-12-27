using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius CC move refusal over loopback Net: immobilized / sitting <c>MoveInput</c> gets one owner-only zero-length
/// <c>MoveState</c> instead of <c>PositionCorrection</c> (#1394 / FIN-490).
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetCcMoveRefusalTests
{
    const int X = 49000, Y = 50000, Z = -3000;
    static CancellationToken Ct => CancellationToken.None;

    public static TheoryData<int, string> LiveImmobilizeSkills { get; } = new()
    {
        { 4515, "TURN_STONE" },
        { 48, "STUN" },
        { 1069, "SLEEP" },
        { 279, "PARALYZE" },
        { 107, "ROOT_MAGICALLY" },
    };

    static int TicksFor(int ms) => (ms + ZoneSimulationSettings.StepMilliseconds - 1) / ZoneSimulationSettings.StepMilliseconds + 1;

    static void ApplyCc(ZoneEntity entity, int skillId, string slot, long nowUnixMs) =>
        Assert.True(ZoneAbnormals.Apply(entity.Abnormals, skillId, 99, durationSeconds: 120, nowUnixMs: nowUnixMs,
            skillLevel: 1, slot: slot));

    static async Task<MoveStateMsg> SendMoveExpectZeroAsync(
        NetMoveVisibilityRig rig,
        NetMoveVisibilityRig.Player who,
        int destDx = 200)
    {
        var entity = who.Entity;
        int sx = entity.X, sy = entity.Y, sz = entity.Z;
        Assert.False(entity.MoveActive);
        await who.DrainAsync();
        await who.MoveAsync(sx + destDx, sy, sz);
        rig.StepTicks(1);
        var frames = await who.DrainAsync();
        Assert.DoesNotContain(frames, f => f.Opcode == NetOpcode.PositionCorrection);
        var moves = frames.Where(f => f.Opcode == NetOpcode.MoveState)
            .Select(f => NetCodec.DecodeMoveState(f.Payload))
            .Where(m => m.EntityValue == who.EntityValue).ToList();
        var move = Assert.Single(moves);
        Assert.Equal(sx, move.OriginX);
        Assert.Equal(sx, move.DestX);
        Assert.Equal(sy, move.OriginY);
        Assert.Equal(sy, move.DestY);
        Assert.Equal(sz, move.OriginZ);
        Assert.Equal(sz, move.DestZ);
        Assert.Equal(sx, who.Entity.X);
        Assert.Equal(sy, who.Entity.Y);
        Assert.Equal(sz, who.Entity.Z);
        Assert.False(who.Entity.MoveActive);
        return move;
    }

    [Theory]
    [MemberData(nameof(LiveImmobilizeSkills))]
    public async Task Live_cc_MoveInput_owner_gets_zero_MoveState_only(int skillId, string slot)
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        ApplyCc(who.Entity, skillId, slot, rig.NowMs);
        await SendMoveExpectZeroAsync(rig, who);
    }

    [Fact]
    public async Task Sitting_MoveInput_owner_gets_zero_MoveState_only()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        // Match SocialSitWireTests: one scheduler tick after sit; logical sitting is set before SitUpTask elapses.
        await who.DrainAsync();
        await who.ActionAsync(ActionProtocol.SitStand);
        rig.StepTicks(1);
        await who.DrainAsync();
        Assert.True(who.Entity.Sitting);
        await SendMoveExpectZeroAsync(rig, who);
    }

    [Fact]
    public async Task Relog_under_turn_stone_MoveInput_zero_MoveState()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        const string account = "ccrelog1394";
        const string hero = "StoneHero";
        SeedFighter(host, account, hero);

        await using (var first = await host.ConnectAsync())
        {
            await first.HelloAsync(timeout.Token);
            await first.AuthWithTicketAsync(account, PlayTicket(host, account).Token, timeout.Token);
            await first.EnterWorldAsync(timeout.Token);
            int id = (int)first.EnteredEntityValue;
            host.World.RunOnWorldThread(() =>
            {
                Assert.True(host.World.TryGetLivePlayerById(id, out var player));
                ApplyCc(player, 4515, "TURN_STONE", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
            });
            await first.DisconnectAsync();
        }

        await using var second = await host.ConnectAsync();
        await second.HelloAsync(timeout.Token);
        await second.AuthWithTicketAsync(account, PlayTicket(host, account).Token, timeout.Token);
        await second.EnterWorldAsync(timeout.Token);
        int relogId = (int)second.EnteredEntityValue;
        Assert.True(relogId > 0);
        host.World.RunOnWorldThread(() =>
        {
            Assert.True(host.World.TryGetLivePlayerById(relogId, out var player));
            Assert.True(ZoneWorld.IsImmobilized(player));
        });

        (int sx, int sy, int sz) = host.World.RunOnWorldThread(() =>
        {
            Assert.True(host.World.TryGetLivePlayerById(relogId, out var player));
            return (player.X, player.Y, player.Z);
        });

        await second.SendAsync(
            NetOpcode.MoveInput,
            NetCodec.EncodeMoveInput(new MoveInputMsg { DestX = sx + 250, DestY = sy, DestZ = sz }),
            timeout.Token);
        host.World.StepSimulation();
        var moveEnv = await second.ExpectAsync(NetOpcode.MoveState, timeout.Token);
        var move = NetCodec.DecodeMoveState(moveEnv.Payload);
        Assert.Equal((ulong)relogId, move.EntityValue);
        Assert.Equal(sx, move.OriginX);
        Assert.Equal(sx, move.DestX);
        var quiet = await second.DrainAsync(timeout.Token, quietMs: 80);
        Assert.DoesNotContain(quiet, f => f.Opcode == NetOpcode.PositionCorrection);
    }

    [Fact]
    public async Task Observer_in_range_gets_nothing_on_refused_immobilized_move()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var frozen = await rig.JoinAsync(X, Y, Z);
        var watcher = await rig.JoinAsync(X + 120, Y, Z);
        ApplyCc(frozen.Entity, 4515, "TURN_STONE", rig.NowMs);
        await watcher.DrainAsync();
        await frozen.MoveAsync(X + 200, Y, Z);
        rig.StepTicks(1);
        await frozen.DrainAsync();
        var observerFrames = await watcher.DrainAsync();
        Assert.DoesNotContain(observerFrames,
            f => f.Opcode == NetOpcode.MoveState &&
                 NetCodec.DecodeMoveState(f.Payload).EntityValue == frozen.EntityValue);
        Assert.DoesNotContain(observerFrames,
            f => f.Opcode == NetOpcode.PositionCorrection &&
                 NetCodec.DecodePositionCorrection(f.Payload).EntityValue == frozen.EntityValue);
    }

    [Fact]
    public async Task Burst_MoveInput_while_immobilized_repeats_the_same_server_position()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        ApplyCc(who.Entity, 4515, "TURN_STONE", rig.NowMs);
        int sx = who.Entity.X, sy = who.Entity.Y, sz = who.Entity.Z;
        await who.DrainAsync();
        for (int i = 0; i < 4; i++)
        {
            await who.MoveAsync(sx + 100 + i * 10, sy, sz);
            rig.StepTicks(1);
        }

        var frames = await who.DrainAsync();
        var moves = frames.Where(f => f.Opcode == NetOpcode.MoveState)
            .Select(f => NetCodec.DecodeMoveState(f.Payload))
            .Where(m => m.EntityValue == who.EntityValue).ToList();
        Assert.Equal(4, moves.Count);
        foreach (var m in moves)
        {
            Assert.Equal(sx, m.OriginX);
            Assert.Equal(sx, m.DestX);
            Assert.Equal(sy, m.OriginY);
            Assert.Equal(sy, m.DestY);
            Assert.Equal(sz, m.OriginZ);
            Assert.Equal(sz, m.DestZ);
        }
    }

    [Fact]
    public async Task Range_refusal_still_sends_PositionCorrection()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        int sx = who.Entity.X, sy = who.Entity.Y, sz = who.Entity.Z;
        await who.DrainAsync();
        await who.MoveAsync(sx + 100_000, sy, sz);
        rig.StepTicks(1);
        var correction = await who.NextCorrectionAsync();
        Assert.Equal(who.EntityValue, correction.EntityValue);
        Assert.Equal(sx, correction.X);
        Assert.Equal(sy, correction.Y);
        Assert.Equal(sz, correction.Z);
    }

    [Fact]
    public async Task Geo_z_drift_refusal_via_ValidatePosition_still_sends_PositionCorrection()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        int sx = who.Entity.X, sy = who.Entity.Y, sz = who.Entity.Z;
        await who.DrainAsync();
        await who.ValidateAsync(sx, sy, sz + 5_000);
        rig.StepTicks(1);
        var correction = await who.NextCorrectionAsync();
        Assert.Equal(sx, correction.X);
        Assert.Equal(sy, correction.Y);
    }

    [Fact]
    public async Task After_cc_expires_MoveInput_moves_normally()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        ApplyCc(who.Entity, 4515, "TURN_STONE", rig.NowMs);
        await SendMoveExpectZeroAsync(rig, who);
        ZoneAbnormals.TickExpired(who.Entity.Abnormals, long.MaxValue);
        Assert.False(ZoneWorld.IsImmobilized(who.Entity));
        await who.DrainAsync();
        await who.MoveAsync(who.Entity.X + 400, who.Entity.Y, who.Entity.Z);
        rig.StepTicks(2);
        var frames = await who.DrainAsync();
        Assert.Contains(frames, f =>
            f.Opcode == NetOpcode.MoveState &&
            NetCodec.DecodeMoveState(f.Payload).DestX == who.Entity.X + 400);
    }

    [Fact]
    public async Task After_stand_up_MoveInput_moves_normally()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        await who.DrainAsync();
        await who.ActionAsync(ActionProtocol.SitStand);
        rig.StepTicks(1);
        await who.DrainAsync();
        Assert.True(who.Entity.Sitting);
        await SendMoveExpectZeroAsync(rig, who);
        rig.StepTicks(TicksFor(ActionProtocol.SitTransitionMillis));
        await who.DrainAsync();
        await who.ActionAsync(ActionProtocol.SitStand);
        rig.StepTicks(1);
        await who.DrainAsync();
        rig.StepTicks(TicksFor(ActionProtocol.SitTransitionMillis));
        Assert.False(who.Entity.SittingInProgress);
        Assert.False(who.Entity.Sitting);
        int destX = who.Entity.X + 350;
        await who.DrainAsync();
        await who.MoveAsync(destX, who.Entity.Y, who.Entity.Z);
        rig.StepTicks(2);
        var frames = await who.DrainAsync();
        Assert.Contains(frames, f =>
            f.Opcode == NetOpcode.MoveState &&
            NetCodec.DecodeMoveState(f.Payload).DestX == destX);
    }

    [Fact]
    public async Task MoveInput_during_cast_behaves_as_before_no_refusal_packet()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        rig.World.RunOnWorldThread(() =>
        {
            Assert.True(rig.World.TryGetLivePlayerById(who.ObjectId, out var player));
            player.CastingUntilMs = rig.NowMs + 60_000;
        });

        await who.DrainAsync();
        await who.MoveAsync(X - 200, Y, Z);
        rig.StepTicks(1);
        var frames = await who.DrainAsync();
        Assert.DoesNotContain(frames, f => f.Opcode == NetOpcode.PositionCorrection);
        Assert.DoesNotContain(frames,
            f => f.Opcode == NetOpcode.MoveState &&
                 NetCodec.DecodeMoveState(f.Payload) is { OriginX: var ox, DestX: var dx } && ox == dx);
        rig.World.RunOnWorldThread(() =>
        {
            Assert.True(rig.World.TryGetLivePlayerById(who.ObjectId, out var player));
            Assert.NotNull(player.Intent.QueuedMove);
        });
    }

    [Fact]
    public async Task Silence_all_4215_still_allows_MoveInput()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        ApplyCc(who.Entity, 4215, "SILENCE_ALL", rig.NowMs);
        Assert.False(ZoneWorld.IsImmobilized(who.Entity));
        int destX = who.Entity.X + 280;
        await who.DrainAsync();
        await who.MoveAsync(destX, who.Entity.Y, who.Entity.Z);
        rig.StepTicks(2);
        var frames = await who.DrainAsync();
        Assert.Contains(frames, f =>
            f.Opcode == NetOpcode.MoveState &&
            NetCodec.DecodeMoveState(f.Payload).DestX == destX);
    }

    static void SeedFighter(NetZoneHost host, string account, string hero)
    {
        var login = new LoginService(
            host.Store,
            host.Handoff,
            WorldStatePunishments.Gate(host.Store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "passpass1234").Ok);
        Assert.True(login.CreateHuman(account, hero, HumanClasses.Fighter).Ok);
    }

    static HandoffTicket PlayTicket(NetZoneHost host, string account)
    {
        var login = new LoginService(
            host.Store,
            host.Handoff,
            WorldStatePunishments.Gate(host.Store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var play = login.Play(account, "passpass1234", "StoneHero", HumanClasses.Fighter);
        Assert.True(play.Ok && play.Value != null);
        return play.Value!;
    }
}