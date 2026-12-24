using System.Diagnostics;
using Fineage.Zone.Interest;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;
using Xunit.Abstractions;

namespace Fineage.Zone.Tests;

/// <summary>Per-tick collect stages must not allocate a full player list every step (#1423).</summary>
[Collection("Zone simulation perf")]
[Trait("Category", "perf")]
public sealed class ZoneCombatCollectPerfTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Auto_attack_collect_with_many_players_stays_within_budget()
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
            p.Player.Intent.AutoAttackTargetId = 8_000_001 + (i % 5);
            entered.Add(p);
        }

        SpawnMonsters(bench.World, x, y, z, count: 30);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        driver.Step(20);
        observer.Clear();
        const int samples = 40;
        long allocBefore = GC.GetAllocatedBytesForCurrentThread();
        driver.Step(samples);
        long allocAfter = GC.GetAllocatedBytesForCurrentThread();
        double allocPerStepKb = (allocAfter - allocBefore) / (double)samples / 1024.0;

        double autoAttackP99 = observer.Percentile("auto-attacks", 0.99);
        double commandsP99 = observer.Percentile("commands", 0.99);
        double totalP99 = observer.StepPercentile(0.99);

        output.WriteLine(
            $"auto-attack collect n={samples}: alloc/step={allocPerStepKb:F1} KiB; commands p99={commandsP99:F2} ms; " +
            $"auto-attacks p99={autoAttackP99:F2} ms; step p99={totalP99:F2} ms");

        Assert.True(allocPerStepKb < 96, $"expected low per-step alloc, got {allocPerStepKb:F1} KiB/step");
        Assert.True(autoAttackP99 < 8, $"auto-attacks collect p99={autoAttackP99:F1} ms");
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
                MaxHp = 5000,
                CurHp = 5000,
                HomeSet = true
            };
            world.PlaceEntity(npc);
            world.EnterAoi(npc.ObjectId, npc.X, npc.Y);
        }
    }

    sealed class SubsystemTimingObserver : ISimulationObserver
    {
        readonly Dictionary<string, List<double>> _stages = new(StringComparer.Ordinal);
        readonly List<double> _steps = [];

        public void StageCompleted(string stage, TickContext tick, int regions, int entities, TimeSpan elapsed)
        {
            if (!_stages.TryGetValue(stage, out var list))
            {
                list = [];
                _stages[stage] = list;
            }

            list.Add(elapsed.TotalMilliseconds);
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
            _steps.Clear();
        }

        public double Percentile(string stage, double p)
        {
            if (!_stages.TryGetValue(stage, out var list) || list.Count == 0)
                return 0;
            list.Sort();
            int index = (int)Math.Clamp(Math.Ceiling(p * list.Count) - 1, 0, list.Count - 1);
            return list[index];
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