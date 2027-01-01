using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1039 PR2 follow-up — Mobius/aCis territory polygons on region mob spawn JSON.</summary>
public sealed class SpawnTerritoryDatapackTests
{
    [Fact]
    public void Talking_island_outdoor_mobs_carry_territory_polygons()
    {
        var map = SpawnCatalog.LoadDefault().GetMap("ti_monsters");
        Assert.True(map.Enabled);
        Assert.All(map.Npcs, row =>
        {
            Assert.NotNull(row.SpawnTerritory);
            Assert.True(row.SpawnTerritory!.Nodes.Count >= 3);
            Assert.True(row.SpawnTerritory.MaxZ >= row.SpawnTerritory.MinZ);
        });
    }

    [Fact]
    public void Training_hall_gremlins_use_cedric_territory()
    {
        var map = SpawnCatalog.LoadDefault().GetMap("training_hall_gremlins");
        var cedric = map.Npcs.Where(row => row.NpcId == 18342 && row.X is > -73_000 and < -70_000).Take(10).ToArray();
        Assert.Equal(10, cedric.Length);
        Assert.All(cedric, row =>
        {
            Assert.NotNull(row.SpawnTerritory);
            Assert.Equal(-3148, row.SpawnTerritory!.MinZ);
            Assert.Equal(-2948, row.SpawnTerritory.MaxZ);
        });
    }

    [Fact]
    public void Quest_mobs_on_talking_island_use_small_quest_territories()
    {
        var rows = SpawnCatalog.LoadDefault().GetMap("ti_quest_monsters").Npcs;
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row =>
        {
            Assert.NotNull(row.SpawnTerritory);
            Assert.InRange(row.Z, row.SpawnTerritory!.MinZ, row.SpawnTerritory.MaxZ);
        });
    }
}