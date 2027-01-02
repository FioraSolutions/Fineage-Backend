using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1039 Tier 3 — roam territory coverage on region mob spawn datapack.</summary>
public sealed class SpawnTerritoryCoverageTier3Tests
{
    /// <summary>Pinned in scripts/patch_spawn_territories.py PINNED_XML.</summary>
    public static TheoryData<string, int, int> FullTerritoryOutdoorMaps { get; } = new()
    {
        { "ti_monsters", 442, 442 },
        { "training_hall_gremlins", 80, 80 },
    };

    [Theory]
    [MemberData(nameof(FullTerritoryOutdoorMaps))]
    public void Pinned_outdoor_maps_attach_territory_to_every_mob_row(string mapId, int expectedCount, int expectedTerritory)
    {
        var map = SpawnCatalog.LoadDefault().GetMap(mapId);
        Assert.True(map.Enabled);
        Assert.Equal(expectedCount, map.Npcs.Count);
        Assert.Equal(expectedTerritory, map.Npcs.Count(row => row.SpawnTerritory is not null));
    }

    [Fact]
    public void Quest_mobs_on_talking_island_use_quest_spawn_territories()
    {
        var rows = SpawnCatalog.LoadDefault().GetMap("ti_quest_monsters").Npcs;
        Assert.Equal(3, rows.Count);
        Assert.All(rows, row => Assert.NotNull(row.SpawnTerritory));
    }

    [Fact]
    public void Elven_starting_forest_mobs_carry_roam_territories_from_elven_starting_xml()
    {
        var map = SpawnCatalog.LoadDefault().GetMap("elven_starting");
        Assert.True(map.Enabled);
        Assert.Equal(846, map.Npcs.Count);

        var attackable = map.Npcs.Where(row => row.Attackable).ToArray();
        int withTerritory = attackable.Count(row => row.SpawnTerritory is not null);
        Assert.InRange(withTerritory, 800, attackable.Length);
        Assert.True(withTerritory >= attackable.Length * 95 / 100,
            $"expected at least 95% of attackable elven forest mobs to have SpawnTerritory, got {withTerritory}/{attackable.Length}");

        var symbolMaker = Assert.Single(map.Npcs, row => row.NpcId == 31_046);
        Assert.Null(symbolMaker.SpawnTerritory);
    }

    [Fact]
    public void Region_mob_maps_meet_minimum_territory_coverage_threshold()
    {
        var catalog = SpawnCatalog.LoadDefault();
        string[] regionMaps =
        [
            "gludio_wasteland",
            "orc_starting",
            "elven_starting",
            "dark_elf_starting",
            "dwarven_starting",
            "giran_devils_isle",
            "aden_tower_of_insolence",
            "others_19_22",
            "oren_ivory_tower",
        ];

        int total = 0;
        int withTerritory = 0;
        foreach (string mapId in regionMaps)
        {
            var map = catalog.GetMap(mapId);
            Assert.True(map.Enabled, mapId);
            total += map.Npcs.Count;
            withTerritory += map.Npcs.Count(row => row.SpawnTerritory is not null);
        }

        Assert.True(total > 0);
        double pct = 100.0 * withTerritory / total;
        Assert.True(pct >= 75.0, $"sample region maps territory coverage {withTerritory}/{total} ({pct:F1}%)");
    }
}