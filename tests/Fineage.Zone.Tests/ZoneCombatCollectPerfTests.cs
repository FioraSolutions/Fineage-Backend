using System.Diagnostics;
using Fineage.Zone.Interest;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;
using Xunit.Abstractions;

namespace Fineage.Zone.Tests;

/// <summary>
/// Auto-attack collect must iterate the live in-world player list without snapshotting it each tick (#1423).
/// </summary>
[Collection("Zone simulation perf")]
[Trait("Category", "perf")]
public sealed class ZoneCombatCollectPerfTests(ITestOutputHelper output)
{
    [Fact]
    public void Player_list_snapshot_allocates_more_than_direct_iteration()
    {
        var roster = new List<ZoneEntity>(40);
        for (int i = 0; i < 40; i++)
            roster.Add(new ZoneEntity { ObjectId = 10_000 + i, Kind = ZoneEntityKind.Player });

        const int iterations = 4_000;
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < iterations; i++)
            _ = new List<ZoneEntity>(roster);
        long snapshotBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        before = GC.GetAllocatedBytesForCurrentThread();
        int touched = 0;
        for (int i = 0; i < iterations; i++)
        {
            foreach (var player in roster)
                touched += player.ObjectId;
        }

        long directBytes = GC.GetAllocatedBytesForCurrentThread() - before;
        output.WriteLine(
            $"collect pattern n={iterations}: snapshot={snapshotBytes / 1024.0:F1} KiB; direct={directBytes / 1024.0:F1} KiB; touched={touched}");
        Assert.True(snapshotBytes > directBytes * 8,
            $"Players()-style copy must allocate substantially more than in-place iteration (snapshot={snapshotBytes}, direct={directBytes})");
    }

    [Fact]
    public async Task Auto_attack_stage_runs_each_step_without_snapshotting_the_roster()
    {
        const int players = 40;
        const int x = -71_100;
        const int y = 258_400;
        const int z = -3148;

        var observer = new SubsystemTimingObserver();
        var loadTest = new LoadTestCombatSettings(enabled: true, teleportEnabled: false, accountPrefix: "loadtest");
        var bench = new WorldBench(
            loadTestCombat: loadTest,
            aoi: new GridAoi(3000),
            includeEnabledMaps: false,
            simulationObserver: observer);
        var clock = new MutableClock { Now = ManualSimulationDriver.FixedStartUtc };
        var driver = new ManualSimulationDriver(bench.World, clock);

        var entered = new List<BenchPlayer>(players);
        for (int i = 0; i < players; i++)
        {
            var p = await bench.EnterAsync(
                account: $"loadtest{i}",
                x: x + (i % 10) * 50,
                y: y + (i / 10) * 50,
                z: z,
                clearRecorder: false);
            int targetId = 8_000_001 + (i % 30);
            p.Player.Intent.AutoAttackTargetId = targetId;
            entered.Add(p);
        }

        SpawnMonsters(bench.World, x, y, z, count: 30);

        foreach (var p in entered)
        {
            int targetId = p.Player.Intent.AutoAttackTargetId;
            Assert.True(
                bench.World.TryGetEntityById(targetId, out var target)
                && target.Kind == ZoneEntityKind.Npc,
                $"target {targetId} must exist before collect samples");
        }

        driver.Step(20);
        for (int i = 0; i < entered.Count; i++)
            entered[i].Player.Intent.AutoAttackTargetId = 8_000_001 + (i % 30);

        observer.Clear();
        const int samples = 40;
        driver.Step(samples);

        int autoAttackSamples = observer.StageSampleCount("auto-attacks");
        int maxAutoAttackEntities = observer.StageMaxEntities("auto-attacks");
        Assert.Equal(samples, autoAttackSamples);
        Assert.True(maxAutoAttackEntities > 0, "auto-attacks collect must schedule at least one player during the window");
        double autoAttackMedian = observer.StageMedian("auto-attacks");
        double totalP99 = observer.StepPercentile(0.99);

        output.WriteLine(
            $"auto-attacks samples={autoAttackSamples} maxEntities={maxAutoAttackEntities} median={autoAttackMedian:F3} ms; step p99={totalP99:F2} ms");

        Assert.True(autoAttackSamples > 0);
        Assert.True(totalP99 < 120, $"step p99={totalP99:F1} ms");
    }

    static void SpawnMonsters(ZoneWorld world, int x, int y, int z, int count)
    {
        for (int i = 0; i < count; i++)
        {
            var npc = new ZoneEntity
            {
                ObjectId = 8_000_001 + i,
                Kind = ZoneEntityKind.Npc,
                NpcId = 20001,
                NpcType = "Monster",
                Attackable = true,
                Aggressive = true,
                Level = 70,
                X = x + (i % 8) * 80,
                Y = y + (i / 8) * 80,
                Z = z,
                MaxHp = 50_000_000,
                CurHp = 50_000_000,
                HomeSet = true
            };
            world.PlaceEntity(npc);
            world.EnterAoi(npc.ObjectId, npc.X, npc.Y);
        }
    }

    sealed class SubsystemTimingObserver : ISimulationObserver
    {
        readonly Dictionary<string, List<double>> _stages = new(StringComparer.Ordinal);
        readonly Dictionary<string, int> _stageMaxEntities = new(StringComparer.Ordinal);
        readonly List<double> _steps = [];

        public void StageCompleted(string stage, TickContext tick, int regions, int entities, TimeSpan elapsed)
        {
            if (!_stages.TryGetValue(stage, out var list))
            {
                list = [];
                _stages[stage] = list;
            }

            list.Add(elapsed.TotalMilliseconds);
            if (_stageMaxEntities.TryGetValue(stage, out int max))
                _stageMaxEntities[stage] = Math.Max(max, entities);
            else
                _stageMaxEntities[stage] = entities;
        }

        public void StageFailed(StageFailure failure) =>
            throw new InvalidOperationException($"stage failed: {failure}");

        public void TicksSkipped(TickContext tick, long skipped) { }

        public void EntitiesHandedOff(TickContext tick, IReadOnlyList<RegionTransfer> transfers) { }

        public void StepCompleted(TickContext tick, TimeSpan elapsed, TimeSpan budget) =>
            _steps.Add(elapsed.TotalMilliseconds);

        public void Clear()
        {
            _stages.Clear();
            _stageMaxEntities.Clear();
            _steps.Clear();
        }

        public int StageMaxEntities(string stage) =>
            _stageMaxEntities.TryGetValue(stage, out int max) ? max : 0;

        public int StageSampleCount(string stage) =>
            _stages.TryGetValue(stage, out var list) ? list.Count : 0;

        public double StageMedian(string stage)
        {
            if (!_stages.TryGetValue(stage, out var list) || list.Count == 0)
                return 0;
            var copy = list.ToList();
            copy.Sort();
            int index = copy.Count / 2;
            return copy[index];
        }

        public double StepPercentile(double p)
        {
            if (_steps.Count == 0)
                return 0;
            var list = _steps.ToList();
            list.Sort();
            int index = (int)Math.Clamp(Math.Ceiling(p * list.Count) - 1, 0, list.Count - 1);
            return list[index];
        }
    }
}