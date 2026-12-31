using System.Text;
using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Interest;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Sub-tick combat timers must not stamp <see cref="ZoneEntity.MoveLastTickMs"/> behind the movement stages'
/// settlement time for this step; otherwise <see cref="ZoneWorld"/> auto-attack reads stale positions
/// (<c>AdvanceMoveSettled</c> error) or qa-smoke fails the server log gate.
/// </summary>
public sealed class MovementSettledTimingTests
{
    const int GremlinNpcId = 20_001;
    const int GremlinObjectId = 9_500_101;
    const int GremlinAttackSpeed = 253;
    static int StepMs => ZoneSimulationSettings.StepMilliseconds;

    static SpawnCatalog ChaseMap() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["movement-settled"] = new("movement-settled", true,
            [
                new SpawnNpcDefinition(GremlinObjectId, GremlinNpcId, "Gremlin",
                    NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: GremlinAttackSpeed,
                    Aggressive: true, AggroRange: 1500, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Mob)> RigAsync(
        IRegionExecutor? executor = null)
    {
        var regions = executor is ParallelRegionExecutor ? new GridRegionPartition(400) : null;
        bool parallel = executor is ParallelRegionExecutor;
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, ChaseMap(), "movement-settled",
            combatRandom: parallel ? null : new Random(42),
            simulationSeed: parallel ? 42ul : null,
            regions: regions,
            regionExecutor: executor ?? SequentialRegionExecutor.Instance);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        Assert.True(kit.World.TryGetEntityById(GremlinObjectId, out var mob));
        player.MaxHp = 50_000;
        player.CurHp = 50_000;
        mob.MaxHp = 50_000;
        mob.CurHp = 50_000;
        return (kit, session, player, mob);
    }

    static long TickCovering(NetTestKit kit, long unixMs)
    {
        kit.AdvanceToTickCovering(unixMs);
        return kit.Now.ToUnixTimeMilliseconds();
    }

    sealed class ConsoleLogCapture : IDisposable
    {
        readonly StringWriter _writer = new();
        readonly TextWriter _previous = Console.Out;

        public ConsoleLogCapture() => Console.SetOut(_writer);

        public string Text => _writer.ToString();

        public void Dispose() => Console.SetOut(_previous);
    }

    static bool LoggedUnadvancedMovement(string log) =>
        log.Contains("unadvanced movement", StringComparison.Ordinal);

    /// <summary>
    /// Player auto-attack with a stale <see cref="ZoneEntity.MoveLastTickMs"/> while a ready-to-act timer fires
    /// sub-tick and re-issues approach move. The next auto-attack stage must not see movement behind the tick.
    /// </summary>
    async Task RunStandingMobSubtickTimerCaseAsync(int msBeforeTick, IRegionExecutor? executor = null)
    {
        var (kit, session, player, mob) = await RigAsync(executor);
        player.TestCombatFuncs = [new SkillStatFunc(CombatStat.PAtkSpd, '=', [300])];
        Assert.Null(await kit.World.TrySelectTargetAsync(session, mob.ObjectId, CancellationToken.None));

        int atkMs = ZoneCombat.AttackTimeMs(300);
        long swingBase = TickCovering(kit, kit.Now.ToUnixTimeMilliseconds());
        long swingStartTarget = swingBase + StepMs;
        kit.AdvanceToTickCovering(swingStartTarget);
        Assert.Null(await kit.World.TryAttackAsync(session, mob.ObjectId, CancellationToken.None));
        long timerDue = player.Attack.SwingEndUnixMs;
        long T = TickCovering(kit, timerDue + msBeforeTick);

        kit.World.RunOnWorldThread(() =>
        {
            player.MoveLastTickMs = T - StepMs;
            player.MoveDestX = mob.X;
            player.MoveDestY = mob.Y;
            player.MoveDestZ = mob.Z;
            player.Running = true;
            kit.World.SetMoveActive(player, true);
            player.X = mob.X + 2500;
            player.Intent.AutoAttackTargetId = mob.ObjectId;
            player.Intent.ClearApproach();
            player.Intent.NextAutoAttackUnixMs = 0;
        });
        session.SelectedTargetId = mob.ObjectId;

        TickCovering(kit, T);
        using var log = new ConsoleLogCapture();
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.True(!player.MoveActive || player.MoveLastTickMs >= T,
            $"player mover must not trail the tick boundary (tick={T} MoveLastTickMs={player.MoveLastTickMs} active={player.MoveActive})");
        Assert.False(LoggedUnadvancedMovement(log.Text),
            $"expected no AdvanceMoveSettled error at tick {T} with timer due {timerDue} (T-{msBeforeTick}); log:\n{log.Text}");
    }

    [Fact]
    public Task Player_stale_MoveLastTickMs_timer_at_T_minus_1_full_step_passes() =>
        RunStandingMobSubtickTimerCaseAsync(msBeforeTick: 1);

    [Fact]
    public Task Player_stale_MoveLastTickMs_timer_at_T_minus_150_full_step_passes() =>
        RunStandingMobSubtickTimerCaseAsync(msBeforeTick: 150);

    [Fact]
    public async Task Npc_chase_stale_MoveLastTickMs_subtick_ready_to_act_full_step_passes()
    {
        var (kit, session, player, mob) = await RigAsync();
        kit.World.SetAggroTarget(mob, player.ObjectId);
        mob.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;

        int atkMs = ZoneCombat.AttackTimeMs(GremlinAttackSpeed);
        long swingBase = TickCovering(kit, kit.Now.ToUnixTimeMilliseconds());
        kit.AdvanceToTickCovering(swingBase + StepMs);
        kit.World.RunOnWorldThread(() =>
            kit.World.NpcMeleeSwingOnStep(mob, player, kit.Now.ToUnixTimeMilliseconds()));
        long timerDue = mob.Attack.SwingEndUnixMs;
        long T = TickCovering(kit, timerDue + 1);

        kit.World.RunOnWorldThread(() =>
        {
            mob.MoveLastTickMs = T - StepMs;
            mob.MoveDestX = player.X;
            mob.MoveDestY = player.Y;
            mob.MoveDestZ = player.Z;
            kit.World.SetMoveActive(mob, true);
            player.X = mob.X + 2500;
        });

        session.SelectedTargetId = mob.ObjectId;
        TickCovering(kit, T);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(!mob.MoveActive || mob.MoveLastTickMs >= T,
            $"npc mover must not trail the tick boundary (tick={T} MoveLastTickMs={mob.MoveLastTickMs} active={mob.MoveActive})");
    }

    [Fact]
    public async Task AdvanceMove_with_earlier_time_does_not_regress_stamp_or_position()
    {
        var (kit, _, _, mob) = await RigAsync();
        kit.World.RunOnWorldThread(() =>
        {
            long stamp = 10_000;
            mob.MoveLastTickMs = stamp;
            mob.MoveDestX = mob.X + 500;
            mob.MoveDestY = mob.Y;
            mob.MoveDestZ = mob.Z;
            kit.World.SetMoveActive(mob, true);
            int x0 = mob.X, y0 = mob.Y;
            kit.World.StopTimedMove(mob, 9_000);
            Assert.Equal((x0, y0), (mob.X, mob.Y));
            Assert.Equal(stamp, mob.MoveLastTickMs);
        });
    }

    [Fact]
    public async Task Chase_with_refreshes_travels_expected_distance_without_double_counting()
    {
        var (kit, session, player, mob) = await RigAsync();
        const float run = 120f;
        player.SetLiveRunSpeed(run);
        player.TestCombatFuncs = [new SkillStatFunc(CombatStat.PAtkSpd, '=', [300])];
        kit.World.RunOnWorldThread(() =>
        {
            mob.X = player.X + 1800;
            mob.Y = player.Y;
        });
        Assert.Null(await kit.World.TrySelectTargetAsync(session, mob.ObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, mob.ObjectId, CancellationToken.None));
        int px0 = player.X, py0 = player.Y;
        kit.World.RunOnWorldThread(() => player.Intent.ApproachAttempts = 0);

        for (int step = 0; step < 25; step++)
        {
            TickCovering(kit, kit.Now.ToUnixTimeMilliseconds() + StepMs);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        }

        double traveled = Math.Sqrt((player.X - px0) * (player.X - px0) + (player.Y - py0) * (player.Y - py0));
        double maxBySpeed = run * (25 * StepMs) / 1000.0 * 1.05;
        Assert.InRange(traveled, 200, maxBySpeed);
    }

    [Fact]
    public Task Parallel_regions_standing_mob_subtick_timer_T_minus_1_passes() =>
        RunStandingMobSubtickTimerCaseAsync(msBeforeTick: 1, executor: new ParallelRegionExecutor(4));

    static double Dist(ZoneEntity a, ZoneEntity b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }
}