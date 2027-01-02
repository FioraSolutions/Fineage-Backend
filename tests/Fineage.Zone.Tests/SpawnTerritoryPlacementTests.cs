using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class SpawnTerritoryPlacementTests
{
    [Fact]
    public void TrySample_picks_walkable_deck_via_territory_midpoint_height_not_resolve_spawn_z()
    {
        var geo = GeoEngineTests.MultiLayerTrainingFloorGeo();
        var territory = new SpawnTerritoryDefinition(
            [(8, 8), (40, 8), (40, 40), (8, 40)],
            MinZ: -604,
            MaxZ: -304);

        Assert.InRange(geo.GetHeight(24, 8, territory.SampleHeightZ), territory.MinZ, territory.MaxZ);

        Assert.True(SpawnTerritoryPlacement.TrySample(territory, new Random(7), geo, out _, out _, out int z));
        Assert.InRange(z, territory.MinZ, territory.MaxZ);
    }

    [Fact]
    public void Aden_cemetery_pinned_territory_spawn_samples_on_25_18_geodata()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        if (dir == null || !File.Exists(Path.Combine(dir, "25_18.l2j")))
            return;

        var geo = GeoEngine.LoadDirectory(dir);
        var row = SpawnCatalog.LoadDefault().GetMap("aden_cemetery").Npcs.First(n => n.ObjectId == 63_402);
        var territory = row.SpawnTerritory!;
        Assert.True(SpawnTerritoryPlacement.TrySample(territory, new Random(1), geo, out _, out _, out int z));
        Assert.InRange(z, territory.MinZ, territory.MaxZ);
    }

    [Fact]
    public void Materialize_spawn_with_territory_does_not_throw_when_geodata_present()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        if (dir == null || !File.Exists(Path.Combine(dir, "25_18.l2j")))
            return;

        var geo = GeoEngine.LoadDirectory(dir);
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            spawnCatalog: SpawnCatalog.LoadDefault(),
            includeEnabledMaps: false,
            activeMapId: "aden_cemetery",
            geo: geo,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        Assert.True(world.TryGetEntityById(63_402, out var npc));
        Assert.InRange(npc.Z, -2776, -2576);
    }
}