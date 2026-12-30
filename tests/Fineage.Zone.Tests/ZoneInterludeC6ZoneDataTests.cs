using System.Text.Json;
using Fineage.Zone.Geo.ZoneTypes;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZoneInterludeC6ZoneDataTests
{
    static readonly string[] ExcludedNames =
    [
        ..Enumerable.Range(1, 11).Select(i => $"Den of Evil {i}"),
        ..Enumerable.Range(1, 3).Select(i => $"Seed of Annihilation {i}"),
        ..Enumerable.Range(1, 27).Select(i => $"godad_swamp_monster{i}"),
        "valakas_ground_zone",
    ];

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "scripts", "run-local-net.sh")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void Production_zone_types_excludes_post_interlude_c6_rows()
    {
        string path = Path.Combine(RepoRoot(), "data", "zone-types.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var names = doc.RootElement.GetProperty("zones").EnumerateArray()
            .Select(z => z.GetProperty("name").GetString() ?? "")
            .ToHashSet(StringComparer.Ordinal);
        foreach (string excluded in ExcludedNames)
            Assert.DoesNotContain(excluded, names);
    }

    [Fact]
    public void Valakas_boss_zone_loads_without_oust_stats()
    {
        var registry = ZoneTypeRegistry.Parse("""
            {"zones":[{"type":"BossZone","name":"Valakas Boss","shape":"NPoly","minZ":-2572,"maxZ":5428,
            "nodes":[[196866,-130845],[229289,-130860],[229176,-98508],[196880,-98498]],
            "stats":{"InvadeTime":"1800000"},"id":12010}]}
            """);
        Assert.Equal(1, registry.CountOf("BossZone"));
    }

    [Fact]
    public void Primeval_town_zone_loads_without_taxById()
    {
        var registry = ZoneTypeRegistry.Parse("""
            {"zones":[{"type":"TownZone","name":"Primeval Isle (Town Zone)","shape":"Cuboid",
            "minZ":-4300,"maxZ":2700,"nodes":[[0,-32768],[32678,0]],"stats":{"townId":"19"},"id":40001}]}
            """);
        Assert.Equal(1, registry.CountOf("TownZone"));
        var flags = new ZoneFlags();
        registry.Profile<TownZoneProfile>().Contribute(10000, -20000, -1000, race: 0, flags);
        Assert.Equal(19, flags.TownId);
        Assert.Equal(0, flags.TownTaxCastleId);
    }

    [Fact]
    public void No_restart_zone_without_restartTime_still_applies()
    {
        var registry = ZoneTypeRegistry.Parse("""
            {"zones":[{"type":"NoRestartZone","name":"space_of_dimension_no_restart1","shape":"NPoly",
            "minZ":-6964,"maxZ":-6064,"nodes":[[-120682,-182923],[-115515,-182923],[-115515,-180121],[-120682,-180121]],"stats":{}}]}
            """);
        Assert.Equal(1, registry.CountOf("NoRestartZone"));
        var flags = new ZoneFlags();
        registry.Profile<NoRestartZoneProfile>().Contribute(-118000, -181500, -6500, race: 0, flags);
        Assert.True(flags.BlocksRestart);
        Assert.Equal(0, flags.RestartTimeMs);
    }
}