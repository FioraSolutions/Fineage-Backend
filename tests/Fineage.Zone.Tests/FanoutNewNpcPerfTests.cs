using System.Diagnostics;
using Fineage.Zone.Interest;
using Fineage.Zone.World;
using Xunit;
using Xunit.Abstractions;

namespace Fineage.Zone.Tests;

/// <summary>Respawn fanout must not scan every online player when most are outside AOI (issue #1423).</summary>
[Trait("Category", "perf")]
public sealed class FanoutNewNpcPerfTests(ITestOutputHelper output)
{
    [Fact]
    public async Task Twenty_mob_fanouts_with_five_hundred_players_complete_in_one_step_budget()
    {
        const int nearPlayers = 100;
        const int farPlayers = 400;
        const int mobFanouts = 20;
        const int xNear = 12_000;
        const int yNear = 12_000;
        const int z = -3400;

        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            aoi: new GridAoi(GridAoi.DefaultCellSize),
            includeEnabledMaps: false);

        for (int i = 0; i < nearPlayers; i++)
            await bench.EnterAsync(x: xNear + (i % 10) * 40, y: yNear + (i / 10) * 40, z: z);
        for (int i = 0; i < farPlayers; i++)
            await bench.EnterAsync(x: xNear + 80_000 + i, y: yNear, z: z);

        bench.Rec.Calls.Clear();

        var fanout = Stopwatch.StartNew();
        for (int m = 0; m < mobFanouts; m++)
        {
            var npc = SpawnMob(bench.World, objectId: 8_000_000 + m, xNear + 20, yNear + 20, z);
            bench.World.FanoutSpawnedNpc(npc);
        }

        fanout.Stop();
        output.WriteLine(
            $"FanoutNewNpc ×{mobFanouts} with {nearPlayers + farPlayers} online players ({nearPlayers} near): {fanout.Elapsed.TotalMilliseconds:F1} ms");
        Assert.True(fanout.ElapsedMilliseconds < 250,
            $"fanout wall time {fanout.Elapsed.TotalMilliseconds:F1} ms (regression guard for #1423)");
    }

    static ZoneEntity SpawnMob(ZoneWorld world, int objectId, int x, int y, int z)
    {
        var npc = new ZoneEntity
        {
            ObjectId = objectId,
            Kind = ZoneEntityKind.Npc,
            NpcId = 20001,
            NpcType = "Monster",
            Attackable = true,
            Level = 1,
            X = x,
            Y = y,
            Z = z,
            MaxHp = 500,
            CurHp = 500
        };
        world.PlaceEntity(npc);
        world.EnterAoi(npc.ObjectId, x, y);
        return npc;
    }
}