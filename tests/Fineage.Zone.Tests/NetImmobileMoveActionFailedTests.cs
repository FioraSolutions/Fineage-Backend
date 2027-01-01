using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// ImmobileBuff (Ultimate Defense 110) and CC immobilize: refused <c>MoveInput</c> sends zero <c>MoveState</c> +
/// <c>ActionFailed</c>; <c>ValidatePosition</c> at click destination corrects to the server anchor (Refs #1481).
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetImmobileMoveActionFailedTests
{
    const int UltimateDefense = 110;
    const int Root = 107;
    const int X = 49000, Y = 50000, Z = -3000;
    const int GeoX = 8, GeoY = 40;
    static CancellationToken Ct => CancellationToken.None;

    static void ApplyUd(NetMoveVisibilityRig rig, ZoneEntity entity)
    {
        var template = TestCatalogs.Game.Skills.Find(UltimateDefense)!;
        Assert.True(template.TryLevelData(1, out var level));
        rig.World.RunOnWorldThread(() =>
            Assert.True(rig.World.ApplyAbnormalFromSkill(template, level, entity)));
    }

    static void ApplyRootSkill(NetMoveVisibilityRig rig, ZoneEntity entity)
    {
        var template = TestCatalogs.Game.Skills.Find(Root)!;
        Assert.True(template.TryLevelData(1, out var level));
        rig.World.RunOnWorldThread(() =>
            Assert.True(rig.World.ApplyAbnormalFromSkill(template, level, entity)));
    }

    static GeoEngine SlopedGround()
    {
        var region = GeoEngine.Region.Flat1(96);
        region.SetComplexBlock(0, 0, (cx, _) => ((short)(96 + cx * 8), GeoEngine.All));
        var geo = new GeoEngine();
        geo.SetRegion(20, 18, region);
        return geo;
    }

    static int GroundZ(GeoEngine geo, int x, int y) => geo.GetHeight(x, y, -5000);

    static async Task<(List<PacketEnvelope> Frames, MoveStateMsg Move)> MoveRefusedAsync(
        NetMoveVisibilityRig rig, NetMoveVisibilityRig.Player who, int destDx = 200)
    {
        var entity = who.Entity;
        int sx = entity.X, sy = entity.Y, sz = entity.Z;
        await who.DrainAsync();
        await who.MoveAsync(sx + destDx, sy, sz);
        rig.StepTicks(1);
        var frames = await who.DrainAsync();
        var moves = frames.Where(f => f.Opcode == NetOpcode.MoveState)
            .Select(f => NetCodec.DecodeMoveState(f.Payload))
            .Where(m => m.EntityValue == who.EntityValue).ToList();
        var move = Assert.Single(moves);
        Assert.Contains(frames, f => f.Opcode == NetOpcode.ActionFailed);
        Assert.Equal(sx, move.DestX);
        Assert.Equal(sx, entity.X);
        Assert.Equal(sy, entity.Y);
        Assert.Equal(sz, entity.Z);
        Assert.False(entity.MoveActive);
        return (frames, move);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Burst_MoveInput_under_immobilize_sends_action_failed_each_time(bool ultimateDefense)
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        if (ultimateDefense)
            ApplyUd(rig, who.Entity);
        else
        {
            var template = TestCatalogs.Game.Skills.Find(Root)!;
            Assert.True(template.TryLevelData(1, out var level));
            rig.World.RunOnWorldThread(() =>
                Assert.True(rig.World.ApplyAbnormalFromSkill(template, level, who.Entity)));
        }

        for (int i = 0; i < 5; i++)
            await MoveRefusedAsync(rig, who, destDx: 120 + i * 15);
    }

    [Fact]
    public async Task ValidatePosition_at_click_destination_under_ud_corrects_to_server_anchor()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        ApplyUd(rig, who.Entity);
        int sx = who.Entity.X, sy = who.Entity.Y, sz = who.Entity.Z;
        int clickX = sx + 400, clickY = sy, bogusZ = sz + 800;
        await who.DrainAsync();
        await who.ValidateAsync(clickX, clickY, bogusZ);
        rig.StepTicks(1);
        var corr = await who.NextCorrectionAsync();
        Assert.Equal(sx, corr.X);
        Assert.Equal(sy, corr.Y);
        Assert.Equal(sz, corr.Z);
        Assert.Equal(sx, who.Entity.X);
    }

    [Fact]
    public async Task After_ultimate_defense_expires_MoveInput_moves_normally()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        ApplyUd(rig, who.Entity);
        await MoveRefusedAsync(rig, who);
        rig.World.RunOnWorldThread(() =>
            ZoneAbnormals.TickExpired(who.Entity.Abnormals, long.MaxValue));
        Assert.False(ZoneWorld.IsImmobilized(who.Entity));
        int destX = who.Entity.X + 350;
        await who.DrainAsync();
        await who.MoveAsync(destX, who.Entity.Y, who.Entity.Z);
        rig.StepTicks(2);
        var frames = await who.DrainAsync();
        Assert.DoesNotContain(frames, f => f.Opcode == NetOpcode.ActionFailed);
        Assert.Contains(frames, f =>
            f.Opcode == NetOpcode.MoveState &&
            NetCodec.DecodeMoveState(f.Payload).DestX == destX);
    }

    [Fact]
    public async Task Root_while_running_stops_at_server_position_and_keeps_run_gait()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        who.Entity.Running = true;
        await who.DrainAsync();
        await who.MoveAsync(who.Entity.X + 600, who.Entity.Y, who.Entity.Z);
        rig.StepTicks(1);
        await who.DrainAsync();
        Assert.True(who.Entity.MoveActive);

        ApplyRootSkill(rig, who.Entity);
        Assert.True(ZoneWorld.IsImmobilized(who.Entity));
        rig.StepTicks(1);
        int anchorX = who.Entity.X;
        int anchorY = who.Entity.Y;
        int anchorZ = who.Entity.Z;
        Assert.False(who.Entity.MoveActive);
        Assert.True(who.Entity.Running);

        await MoveRefusedAsync(rig, who);
        Assert.Equal(anchorX, who.Entity.X);
        Assert.True(who.Entity.Running);

        rig.World.RunOnWorldThread(() =>
            ZoneAbnormals.TickExpired(who.Entity.Abnormals, long.MaxValue));
        int destX = who.Entity.X + 300;
        await who.DrainAsync();
        await who.MoveAsync(destX, who.Entity.Y, who.Entity.Z);
        rig.StepTicks(2);
        var move = await who.NextMoveOfAsync(who);
        Assert.True(who.Entity.Running);
        Assert.Equal(destX, move.DestX);
    }

    [Fact]
    public async Task Ultimate_defense_applied_mid_run_stops_cleanly_at_server_position()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        who.Entity.Running = true;
        await who.DrainAsync();
        await who.MoveAsync(who.Entity.X + 500, who.Entity.Y, who.Entity.Z);
        rig.StepTicks(2);
        await who.DrainAsync();
        Assert.True(who.Entity.MoveActive);

        rig.StepTicks(1);
        ApplyUd(rig, who.Entity);
        int ax = who.Entity.X, ay = who.Entity.Y, az = who.Entity.Z;
        Assert.False(who.Entity.MoveActive);
        Assert.True(who.Entity.Running);
        var frames = await who.DrainAsync();
        Assert.Contains(frames, f => f.Opcode == NetOpcode.ActionFailed);
        await MoveRefusedAsync(rig, who);
        Assert.Equal(ax, who.Entity.X);
        Assert.Equal(ay, who.Entity.Y);
        Assert.Equal(az, who.Entity.Z);
    }

    [Fact]
    public async Task Sloped_geo_under_ud_correction_z_matches_server_ground()
    {
        var geo = SlopedGround();
        int gz = GroundZ(geo, GeoX, GeoY);
        var rig = await NetMoveVisibilityRig.StartAsync(Ct, geo: geo);
        await using var _ = rig;
        var who = await rig.JoinAsync(GeoX, GeoY, gz);
        ApplyUd(rig, who.Entity);
        rig.World.RunOnWorldThread(() =>
        {
            Assert.True(geo.HasGeo(who.Entity.X, who.Entity.Y));
            Assert.Equal(gz, who.Entity.Z);
        });
        int sx = who.Entity.X, sy = who.Entity.Y, sz = who.Entity.Z;
        await who.ValidateAsync(sx + 80, sy, sz + 2000);
        rig.StepTicks(1);
        var corr = await who.NextCorrectionAsync();
        Assert.Equal(sx, corr.X);
        Assert.Equal(sy, corr.Y);
        Assert.Equal(sz, corr.Z);
    }

    [Fact]
    public async Task Action_failed_on_immobilized_move_does_not_abort_cast()
    {
        var rig = await NetMoveVisibilityRig.StartAsync(Ct);
        await using var _ = rig;
        var who = await rig.JoinAsync(X, Y, Z);
        long castEnd = rig.NowMs + 60_000;
        rig.World.RunOnWorldThread(() => who.Entity.CastingUntilMs = castEnd);
        ApplyUd(rig, who.Entity);
        await MoveRefusedAsync(rig, who);
        Assert.True(who.Entity.CastingUntilMs >= castEnd);
    }
}