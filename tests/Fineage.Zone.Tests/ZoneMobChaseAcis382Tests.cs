using System.Diagnostics;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Npcs;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;
using Xunit.Abstractions;

namespace Fineage.Zone.Tests;

/// <summary>aCis 382 mob melee chase (#1538): open-field hits, standing target +75, LOS path, load smoke.</summary>
public sealed class ZoneMobChaseAcis382Tests(ITestOutputHelper output)
{
    const int WatchmanNpcId = 21_102;
    const int BowNpcId = 18_021;
    const int RunSeconds = 60;
    static int _nextObj = 9_110_000;

    sealed class AlwaysHitRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    readonly record struct ChaseMetrics(int Swings, int HpLost, double MinDist, double FirstSwingDist, int Ticks);

    static SpawnNpcDefinition MobFromTemplate(int objectId, int npcId, int x, int y, int z)
    {
        var t = NpcCatalog.LoadDefault().Get(npcId);
        return new SpawnNpcDefinition(
            objectId, npcId, t.Name, x, y, z, 0,
            t.Attackable, (int)t.Hp, t.RunSpeed, t.WalkSpeed, 60, 0,
            t.Title, t.Type, t.Level,
            AttackSpeed: t.AttackSpeed, AttackRange: t.AttackRange,
            Aggressive: t.Aggressive, AggroRange: t.AggroRange,
            ClanHelpRange: t.ClanHelpRange, Clans: t.Clans, Dex: t.Dex,
            AiSkills: t.AiSkills, MinSkillChance: 0, MaxSkillChance: 0, Lethalable: t.Lethalable);
    }

    static NetTestKit CreateKit(IReadOnlyList<SpawnNpcDefinition> mobs, GeoEngine? geo = null, ulong seed = 42_1538) =>
        new(LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["chase"] = new("chase", true, mobs)
            }),
            "chase",
            geo ?? GeoEngine.Empty,
            combatRandom: new AlwaysHitRoll(),
            simulationSeed: seed);

    static async Task<(ZoneSession Session, ZoneEntity Player, ZoneWorld World, NetBridgeRecorder Rec)> EnterAsync(
        NetTestKit kit, int x, int y, int z)
    {
        var (session, player) = await kit.EnterAsync(x: x, y: y, z: z);
        var rec = kit.Record();
        return (session, player, kit.World, rec);
    }

    static async Task StartRunAsync(ZoneWorld world, ZoneSession session, ZoneEntity player, int headingX)
    {
        player.Running = true;
        Assert.Null(await world.TryMoveAsync(session, headingX, player.Y, player.Z, CancellationToken.None));
    }

    async Task<ChaseMetrics> RunStraightChaseAsync(
        float playerRun, int mobBehind, int ticks, ulong seed = 42_1538)
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        var kit = CreateKit([MobFromTemplate(mobOid, WatchmanNpcId, px - mobBehind, py, pz)], seed: seed);
        var (session, player, world, rec) = await EnterAsync(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        world.RefreshRunSpeed(mob!);
        player.SetLiveRunSpeed(playerRun);
        int hp0 = player.MaxHp;
        player.CurHp = hp0;

        world.SetAggroTarget(mob!, player.ObjectId);
        mob!.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;
        await StartRunAsync(world, session, player, px + 25_000);

        int swings = 0;
        double minDist = double.MaxValue;
        double firstSwingDist = -1;
        long stepMs = ZoneSimulationSettings.StepMilliseconds;

        for (int t = 0; t < ticks; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + stepMs);
            if (!player.MoveActive)
                await world.TryMoveAsync(session, player.X + 25_000, player.Y, player.Z, CancellationToken.None);

            int before = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Count;
            world.StepSimulationWithoutEconomyWait();
            foreach (var args in rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Skip(before))
            {
                if (args[1] is AttackMsg atk && atk.AttackerObjectId == mobOid)
                {
                    swings++;
                    if (firstSwingDist < 0)
                        firstSwingDist = Dist(mob, player);
                }
            }

            double d = Dist(mob, player);
            if (d < minDist)
                minDist = d;
        }

        int hpLost = hp0 - player.CurHp;
        return new(swings, hpLost, minDist, firstSwingDist, ticks);
    }

    static double Dist(ZoneEntity a, ZoneEntity b)
    {
        double dx = a.X - b.X, dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    [Theory]
    [InlineData(126.5f)]
    [InlineData(137.5f)]
    public async Task Straight_run_60s_lands_melee_hits_and_hp_loss(float playerRun)
    {
        int ticks = RunSeconds * 1000 / (int)ZoneSimulationSettings.StepMilliseconds;
        var m = await RunStraightChaseAsync(playerRun, mobBehind: 100, ticks);
        output.WriteLine($"straight60s runSpeed={playerRun} swings={m.Swings} hpLost={m.HpLost} minDist={m.MinDist:F1}");
        Assert.True(m.Swings >= 5, $"swings={m.Swings} minDist={m.MinDist:F1}");
        Assert.True(m.HpLost >= 1, $"hpLost={m.HpLost} swings={m.Swings}");
    }

    [Theory]
    [InlineData(100)]
    [InlineData(150)]
    [InlineData(200)]
    public async Task Straight_run_works_from_multiple_start_offsets(int behind)
    {
        int ticks = RunSeconds * 1000 / (int)ZoneSimulationSettings.StepMilliseconds;
        var m = await RunStraightChaseAsync(126.5f, behind, ticks, seed: (ulong)(behind + 1538));
        Assert.True(m.Swings >= 5, $"behind={behind} swings={m.Swings}");
        Assert.True(m.HpLost >= 1);
    }

    [Fact]
    public async Task Circle_run_still_lands_hits()
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        var kit = CreateKit([MobFromTemplate(mobOid, WatchmanNpcId, px - 80, py, pz)]);
        var (session, player, world, rec) = await EnterAsync(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        world.RefreshRunSpeed(mob!);
        player.SetLiveRunSpeed(126.5f);
        player.CurHp = player.MaxHp;
        world.SetAggroTarget(mob!, player.ObjectId);
        mob!.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;
        player.Running = true;

        int swings = 0;
        int ticks = 300;
        for (int t = 0; t < ticks; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            double ang = t * 0.12;
            int dx = (int)(Math.Cos(ang) * 400);
            int dy = (int)(Math.Sin(ang) * 400);
            await world.TryMoveAsync(session, px + dx, py + dy, pz, CancellationToken.None);
            int before = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Count;
            world.StepSimulationWithoutEconomyWait();
            swings += rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Skip(before)
                .Count(a => a[1] is AttackMsg atk && atk.AttackerObjectId == mobOid);
        }

        Assert.True(swings >= 5);
        Assert.True(player.CurHp < player.MaxHp - 1);
    }

    [Fact]
    public async Task Faster_player_mob_never_catches()
    {
        var m = await RunStraightChaseAsync(200f, 50, ticks: 200, seed: 99);
        Assert.Equal(0, m.Swings);
        Assert.True(m.MinDist > 40);
    }

    [Fact]
    public async Task Standing_player_first_swing_within_75_and_repeats()
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        var kit = CreateKit([MobFromTemplate(mobOid, WatchmanNpcId, px - 90, py, pz)]);
        var (session, player, world, rec) = await EnterAsync(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        world.RefreshRunSpeed(mob!);
        player.SetLiveRunSpeed(126.5f);
        player.CurHp = player.MaxHp;
        world.SetAggroTarget(mob!, player.ObjectId);
        mob!.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;

        for (int t = 0; t < 50; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            player.Running = true;
            await world.TryMoveAsync(session, px + 120, py, pz, CancellationToken.None);
            world.StepSimulationWithoutEconomyWait();
        }

        StopMove(world, session, player);
        session.X = player.X;
        session.Y = player.Y;
        double firstSwingDist = -1;
        int swings = 0;
        for (int t = 0; t < 250; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            int before = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Count;
            world.StepSimulationWithoutEconomyWait();
            foreach (var args in rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Skip(before))
            {
                if (args[1] is AttackMsg atk && atk.AttackerObjectId == mobOid)
                {
                    swings++;
                    if (firstSwingDist < 0)
                        firstSwingDist = Dist(mob!, player);
                }
            }

            if (swings >= 3)
                break;
        }

        Assert.True(firstSwingDist > 0 && firstSwingDist <= 75, $"firstSwingDist={firstSwingDist} mobDistNow={Dist(mob!, player)}");
        Assert.True(swings >= 2);
        Assert.False(mob!.MoveActive || Dist(mob, player) > 90,
            "mob should settle in range and keep swinging, not oscillate away");
    }

    static void StopMove(ZoneWorld world, ZoneSession session, ZoneEntity player)
    {
        player.Running = false;
        world.SetMoveActive(player, false);
        player.MovePath.Clear();
    }

    [Fact]
    public async Task Bow_mob_keeps_attack_range_offset_not_melee_stack()
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        int playerX = px + 800;
        var kit = CreateKit([MobFromTemplate(mobOid, BowNpcId, px, py, pz)]);
        var (session, player, world, rec) = await EnterAsync(kit, playerX, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        world.RefreshRunSpeed(mob!);
        world.SetAggroTarget(mob!, player.ObjectId);
        mob!.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;

        double firstSwingDist = -1;
        for (int t = 0; t < 200; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            int before = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Count;
            world.StepSimulationWithoutEconomyWait();
            foreach (var args in rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)).Skip(before))
            {
                if (args[1] is AttackMsg atk && atk.AttackerObjectId == mobOid && firstSwingDist < 0)
                    firstSwingDist = Dist(mob, player);
            }
        }

        var think = world.MobMeleeThinkRangeFor(mob, player);
        Assert.True(firstSwingDist > 400,
            $"bow mob first swing too close dist={firstSwingDist:F0} thinkRange={think.Range} offset={think.ChaseOffset}");
        Assert.True(Dist(mob, player) > 200, $"bow mob stacked dist={Dist(mob, player):F0}");
    }

    [Fact]
    public async Task Leash_break_returns_mob_home()
    {
        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        var kit = CreateKit([MobFromTemplate(mobOid, WatchmanNpcId, px - 40, py, pz)]);
        var (session, player, world, _) = await EnterAsync(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        int homeX = mob!.HomeX > 0 ? mob.HomeX : mob.X;
        int homeY = mob.HomeY > 0 ? mob.HomeY : mob.Y;
        world.SetAggroTarget(mob, player.ObjectId);
        player.X = px + ZoneCombat.AggroForgetRange + 1500;
        player.Y = py;
        session.X = player.X;
        session.Y = player.Y;

        for (int t = 0; t < 60; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            world.StepSimulationWithoutEconomyWait();
            if (mob.AggroTargetId == 0)
                break;
        }

        Assert.Equal(0, mob.AggroTargetId);
        Assert.True(mob.ReturningHome || Math.Abs(mob.X - homeX) < 800);
    }

    [Fact]
    public void Mob_think_range_matches_acis_382_moving_and_standing()
    {
        using var bench = new WorldBench(LoadTestCombatSettings.Disabled, geo: GeoEngine.Empty);
        var npc = new ZoneEntity { AttackRange = 40, CollisionRadius = 11, MoveActive = false };
        var still = new ZoneEntity { CollisionRadius = 9, MoveActive = false };
        var moving = new ZoneEntity { CollisionRadius = 9, MoveActive = true };

        var standCheck = bench.World.MobMeleeThinkRangeFor(npc, still);
        Assert.Equal(60, standCheck.Range);
        Assert.Equal(60, standCheck.ChaseOffset);

        npc.MoveActive = true;
        var chase = bench.World.MobMeleeThinkRangeFor(npc, moving);
        Assert.Equal(90, chase.Range);
        Assert.Equal(60, chase.ChaseOffset);
    }

    [Fact]
    public void Player_attack_reach_helper_unchanged()
    {
        Assert.Equal(60, ZoneCombat.AttackReach(40, ZoneCombat.PlayerCollisionRadius, 11));
    }

    [Fact]
    public async Task Wall_blocks_los_mob_paths_or_stops_without_melee_stack()
    {
        // NetPlayerLosTests wall (region 21_19): ~60u apart, LOS blocked until path wraps.
        var region = GeoEngine.Region.Flat1((short)NetTestKit.ElfZ);
        region.SetComplexBlock(103, 66, (cx, cy) =>
            cx >= 6 ? ((short)(NetTestKit.ElfZ + 600), (byte)0) : ((short)NetTestKit.ElfZ, GeoEngine.All));
        var geo = new GeoEngine();
        geo.SetRegion(21, 19, region);

        int mobOid = _nextObj++;
        int px = NetTestKit.ElfX, py = NetTestKit.ElfY, pz = NetTestKit.ElfZ;
        int mx = NetTestKit.ElfX + 60;
        var kit = CreateKit([MobFromTemplate(mobOid, WatchmanNpcId, mx, py, pz)], geo);
        var (_, player, world, _) = await EnterAsync(kit, px, py, pz);
        world.TryGetEntityById(mobOid, out var mob);
        world.RefreshRunSpeed(mob!);
        StopMove(world, null!, player);
        Assert.False(world.CanSeeTarget(mob!, player), "wall must block initial LOS");
        world.SetAggroTarget(mob!, player.ObjectId);
        mob!.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;

        int hp0 = player.CurHp;
        for (int t = 0; t < 400; t++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            world.StepSimulationWithoutEconomyWait();
        }

        bool hit = player.CurHp < hp0;
        bool pathing = mob.PathfindPending || mob.MovePath.Count > 0;
        bool noRoute = world.NpcHasCachedNoRoute(mob, mob.X, mob.Y, player.X, player.Y);
        Assert.True(hit || pathing || noRoute,
            $"expected path around wall, a hit, or no-route cache; hpLost={hp0 - player.CurHp} dist={Dist(mob, player):F0} path={mob.MovePath.Count}");
        Assert.False(!hit && !world.CanSeeTarget(mob, player) && Dist(mob, player) < 12,
            "must not slide into melee on the player while LOS stays blocked without a hit");
    }

    [Fact]
    public async Task Hundred_mob_chase_step_wall_time_regression()
    {
        var mobs = new List<SpawnNpcDefinition>();
        int baseX = NetTestKit.ElfX, baseY = NetTestKit.ElfY;
        for (int i = 0; i < 100; i++)
            mobs.Add(MobFromTemplate(_nextObj++, WatchmanNpcId, baseX - 60 - i % 5, baseY + i * 3, NetTestKit.ElfZ));

        var observer = new StepTimingObserver();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["load"] = new("load", true, mobs) }),
            "load",
            GeoEngine.Empty,
            combatRandom: new AlwaysHitRoll(),
            simulationObserver: observer,
            simulationSeed: 1538);
        var (_, player) = await kit.EnterAsync(x: baseX, y: baseY, z: NetTestKit.ElfZ);
        var world = kit.World;
        player.SetLiveRunSpeed(126.5f);
        player.Running = true;
        foreach (var row in mobs)
        {
            if (world.TryGetEntityById(row.ObjectId, out var mob))
            {
                world.SetAggroTarget(mob, player.ObjectId);
                mob.AttackTimeoutAtMs = kit.Now.ToUnixTimeMilliseconds() + 600_000;
            }
        }

        const int warmup = 20;
        const int samples = 80;
        for (int i = 0; i < warmup + samples; i++)
        {
            kit.AdvanceToTickCovering(kit.Now.ToUnixTimeMilliseconds() + ZoneSimulationSettings.StepMilliseconds);
            world.StepSimulationWithoutEconomyWait();
        }

        double median = observer.MedianAfterWarmup(warmup);
        output.WriteLine($"load100 medianStepMs={median:F2} (warmup={warmup} samples={samples})");
        Assert.True(median < 120, $"100-mob chase median step={median:F1}ms (budget 200ms)");
    }

    sealed class StepTimingObserver : ISimulationObserver
    {
        readonly List<double> _ms = [];

        public void StageCompleted(string stage, TickContext tick, int regions, int entities, TimeSpan elapsed) { }

        public void StageFailed(StageFailure failure) => throw new InvalidOperationException(failure.ToString());

        public void TicksSkipped(TickContext tick, long skipped) { }

        public void EntitiesHandedOff(TickContext tick, IReadOnlyList<RegionTransfer> transfers) { }

        public void StepCompleted(TickContext tick, TimeSpan elapsed, TimeSpan budget) =>
            _ms.Add(elapsed.TotalMilliseconds);

        public double MedianAfterWarmup(int warmup)
        {
            var tail = _ms.Skip(warmup).OrderBy(x => x).ToList();
            return tail[tail.Count / 2];
        }
    }
}