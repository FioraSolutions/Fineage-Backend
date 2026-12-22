using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Tracks FioraSolutions/Fineage#2394: Dwarf Mithril Mines training gremlins must materialize on the walkable
/// platform (geo deck), not on the mine floor from datapack territory minZ.
/// </summary>
public sealed class DwarfTrainingGremlinSpawnTests
{
    static readonly (int X, int Y, int DatapackZ) DwarfGremlinHome = (107977, -173699, -304);

    [Fact]
    public void Materialized_gremlin_uses_resolve_spawn_z_when_geodata_present()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        if (dir == null || !File.Exists(Path.Combine(dir, "23_12.l2j")))
            return;

        var geo = GeoEngine.LoadDirectory(dir);
        var row = SpawnCatalog.LoadDefault().GetMap("training_hall_gremlins").Npcs
            .First(n => n.ObjectId == 93_175);
        Assert.Equal(DwarfGremlinHome.X, row.X);
        Assert.Equal(DwarfGremlinHome.DatapackZ, row.Z);

        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            spawnCatalog: SpawnCatalog.LoadDefault(),
            includeEnabledMaps: false,
            activeMapId: "training_hall_gremlins",
            geo: geo,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        Assert.True(world.TryGetEntityById(row.ObjectId, out var npc));
        int expected = geo.ResolveSpawnZ(row.X, row.Y, row.Z);
        Assert.Equal(expected, npc.Z);
        Assert.InRange(npc.Z, -520, -380);
    }
}