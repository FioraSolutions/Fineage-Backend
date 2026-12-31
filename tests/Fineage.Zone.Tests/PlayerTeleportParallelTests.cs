using System.Reflection;
using Fineage.Zone.Simulation;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// <see cref="ZoneWorld"/> teleport/spawn trackers must stay consistent when region stages use
/// <see cref="ParallelRegionExecutor"/> and deaths/relocates overlap.
/// </summary>
[Trait("Category", "Slow")]
public sealed class PlayerTeleportParallelTests
{
    static readonly MethodInfo Relocate = typeof(ZoneWorld).GetMethod(
        "Relocate",
        BindingFlags.Instance | BindingFlags.NonPublic)!;

    [Fact]
    public async Task Four_workers_concurrent_death_and_relocate_leave_no_stuck_pending()
    {
        const int workerCount = 4;
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000);
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => now,
            regionExecutor: new ParallelRegionExecutor(workerCount),
            simulationSeed: 0x1590_4d5d,
            playerSpawnProtectionSeconds: 8);
        var players = new List<BenchPlayer>();
        for (int i = 0; i < 12; i++)
        {
            int x = NetTestKit.ElfX + i * GridRegionPartition.MapTileSize / 2;
            players.Add(await bench.EnterAsync($"tp{i}", $"Tp{i}", level: 40, x: x));
        }

        var rng = new Random(0x1590);
        for (int step = 0; step < 100; step++)
        {
            var hammer = new Task[workerCount];
            for (int w = 0; w < workerCount; w++)
            {
                hammer[w] = Task.Run(() =>
                {
                    var subject = players[rng.Next(players.Count)];
                    if (subject.Player.Dead)
                        return;
                    switch (rng.Next(4))
                    {
                        case 0:
                            Relocate.Invoke(bench.World,
                            [
                                subject.Player,
                                subject.Player.X + rng.Next(-80, 80),
                                subject.Player.Y + rng.Next(-80, 80),
                                subject.Player.Z,
                                (int?)null,
                                true,
                                (int?)null,
                                true
                            ]);
                            break;
                        case 1:
                            bench.World.ApplyPlayerDeathOnStep(subject.Player, 0);
                            break;
                        default:
                            bench.World.DiscardPlayerTeleportSpawnShieldTracking(subject.Player);
                            break;
                    }
                });
            }

            await Task.WhenAll(hammer);
            now = now.AddMilliseconds(ZoneSimulationSettings.StepMilliseconds);
            bench.World.RunSimulationStep();
        }

        now = now.AddMilliseconds(ZonePlayerSpawnSettings.ClientTeleportPendingTimeoutMs + 5_000);
        for (int i = 0; i < 12; i++)
            bench.World.RunSimulationStep();

        foreach (var subject in players)
        {
            if (subject.Player.Session is not { InWorld: true })
                continue;
            Assert.False(subject.Player.ClientTeleportPending);
            if (!bench.World.IsPlayerSpawnShielded(subject.Player))
                Assert.Equal(0, subject.Player.SpawnProtectedUntilMs);
        }
    }
}