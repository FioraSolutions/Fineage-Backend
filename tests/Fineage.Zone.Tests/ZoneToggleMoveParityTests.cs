using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>L2PlayerAI.thinkCast</c>: toggles must not halt timed movement (issue #1540).
/// Pose toggles (Fake Death, Relax, Chameleon Rest) halt in their own side-effect hooks.
/// </summary>
public sealed class ZoneToggleMoveParityTests
{
    const int FakeDeath = 60;
    const int HolyBlade = 196;
    const int SilentMove = 221;
    const int Relax = 226;

    sealed record RunSample(int X, int Y, int Z, bool MoveActive, long WallUnixMs);

    static async Task<(NetTestKit Kit, NetBridgeRecorder Rec, ZoneSession Session, ZoneEntity Player, ManualSimulationDriver Driver)>
        SetupRunAsync(int classId = 7, int level = 40)
    {
        var clock = new MutableClock { Now = ManualSimulationDriver.FixedStartUtc };
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty, clock: () => clock.Now);
        var driver = new ManualSimulationDriver(kit.World, clock);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: classId, level: level);
        kit.World.RefreshPlayerMaxima(player, fanout: false);
        player.CurMp = player.MaxMp;
        return (kit, rec, session, player, driver);
    }

    static async Task StartLongRunOnKitAsync(NetTestKit kit, ZoneSession session, ZoneEntity player)
    {
        player.Running = true;
        Assert.Null(await kit.World.TryMoveAsync(session, player.X + 5000, player.Y, player.Z, CancellationToken.None));
        Assert.True(player.MoveActive);
    }

    static async Task<List<RunSample>> TraceRunAsync(int totalSteps, int? holyBladeAtStep)
    {
        var (kit, _, session, player, driver) = await SetupRunAsync();
        player.KnownSkills[HolyBlade] = 1;
        await StartLongRunOnKitAsync(kit, session, player);
        int destX = player.MoveDestX;
        var samples = new List<RunSample>(totalSteps + 1);
        samples.Add(new(player.X, player.Y, player.Z, player.MoveActive, driver.WallUnixMs));

        for (int step = 0; step < totalSteps; step++)
        {
            driver.Step();
            if (holyBladeAtStep == step)
                Assert.Null(await kit.World.TrySkillUseAsync(session, HolyBlade, 0, CancellationToken.None));
            samples.Add(new(player.X, player.Y, player.Z, player.MoveActive, driver.WallUnixMs));
        }

        Assert.Equal(destX, player.MoveDestX);
        return samples;
    }

    [Fact]
    public async Task Aura_toggle_while_running_keeps_timed_move_and_skips_stop_move()
    {
        var (kit, rec, session, player, driver) = await SetupRunAsync();
        player.KnownSkills[HolyBlade] = 1;
        await StartLongRunOnKitAsync(kit, session, player);
        int destX = player.MoveDestX, destY = player.MoveDestY, destZ = player.MoveDestZ;
        lock (rec.Calls)
            rec.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, HolyBlade, 0, CancellationToken.None));

        Assert.True(player.MoveActive);
        Assert.Equal(destX, player.MoveDestX);
        Assert.Equal(destY, player.MoveDestY);
        Assert.Equal(destZ, player.MoveDestZ);
        Assert.Contains(player.Abnormals, a => a.Id == HolyBlade);
        Assert.Empty(MoveVisibilityMailbox.MovesFor(rec, player.ObjectId, player.ObjectId));

        driver.Advance(TimeSpan.FromSeconds(120));
        Assert.False(player.MoveActive);
        Assert.Equal(destX, player.X);
        Assert.Equal(destY, player.Y);
        Assert.Equal(destZ, player.Z);
    }

    [Fact]
    public async Task Aura_toggle_mid_run_matches_baseline_position_each_tick_and_arrival_time()
    {
        const int steps = 40;
        var baseline = await TraceRunAsync(steps, holyBladeAtStep: null);
        var withToggle = await TraceRunAsync(steps, holyBladeAtStep: 3);
        Assert.Equal(baseline.Count, withToggle.Count);
        for (int i = 0; i < baseline.Count; i++)
        {
            Assert.Equal(baseline[i].X, withToggle[i].X);
            Assert.Equal(baseline[i].Y, withToggle[i].Y);
            Assert.Equal(baseline[i].Z, withToggle[i].Z);
            Assert.Equal(baseline[i].MoveActive, withToggle[i].MoveActive);
            Assert.Equal(baseline[i].WallUnixMs, withToggle[i].WallUnixMs);
        }
    }

    [Fact]
    public async Task Relax_while_running_stops_and_sits()
    {
        var (kit, _, session, player, _) = await SetupRunAsync();
        player.KnownSkills[Relax] = 1;
        player.CurMp = 500;
        if (player.MaxHp > 1)
            player.CurHp = player.MaxHp - 1;
        await StartLongRunOnKitAsync(kit, session, player);

        Assert.Null(await kit.World.TrySkillUseAsync(session, Relax, 0, CancellationToken.None));

        Assert.False(player.MoveActive);
        Assert.True(player.Sitting);
        Assert.Contains(player.Abnormals, a => a.Id == Relax);
    }

    [Fact]
    public async Task Toggle_refused_on_low_mp_while_running_leaves_run_untouched()
    {
        var (kit, rec, session, player, driver) = await SetupRunAsync();
        player.KnownSkills[SilentMove] = 1;
        player.CurMp = 0;
        await StartLongRunOnKitAsync(kit, session, player);
        int destX = player.MoveDestX, destY = player.MoveDestY, destZ = player.MoveDestZ;
        lock (rec.Calls)
            rec.Calls.Clear();

        Assert.Equal(SkillProtocol.Mp, await kit.World.TrySkillUseAsync(session, SilentMove, 0, CancellationToken.None));
        Assert.True(player.MoveActive);
        Assert.Equal(destX, player.MoveDestX);
        Assert.Empty(MoveVisibilityMailbox.MovesFor(rec, player.ObjectId, player.ObjectId));

        driver.Advance(TimeSpan.FromSeconds(120));
        Assert.Equal(destX, player.X);
        Assert.Equal(destY, player.Y);
        Assert.Equal(destZ, player.Z);
    }

    [Fact]
    public async Task Toggle_on_and_off_quickly_while_running_keeps_move_and_clears_abnormal()
    {
        var (kit, rec, session, player, driver) = await SetupRunAsync();
        player.KnownSkills[SilentMove] = 1;
        await StartLongRunOnKitAsync(kit, session, player);
        int destX = player.MoveDestX;
        lock (rec.Calls)
            rec.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, SilentMove, 0, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, SilentMove, 0, CancellationToken.None));
        Assert.DoesNotContain(player.Abnormals, a => a.Id == SilentMove);
        Assert.True(player.MoveActive);
        Assert.Empty(MoveVisibilityMailbox.MovesFor(rec, player.ObjectId, player.ObjectId));

        driver.Advance(TimeSpan.FromSeconds(120));
        Assert.Equal(destX, player.X);
    }

    [Fact]
    public async Task Fake_death_toggle_while_running_still_halts_movement()
    {
        var (kit, _, session, player, _) = await SetupRunAsync(classId: 7);
        player.KnownSkills[FakeDeath] = 1;
        player.CurMp = 500;
        await StartLongRunOnKitAsync(kit, session, player);

        Assert.Null(await kit.World.TrySkillUseAsync(session, FakeDeath, 0, CancellationToken.None));

        Assert.False(player.MoveActive);
        Assert.True(player.FakeDeath);
    }
}