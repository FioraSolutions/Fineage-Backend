using System.Text.Json;
using System.Xml.Linq;
using Fineage.Zone.Geo.ZoneTypes;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class ZoneInterludeC6ZoneDataTests
{
    static readonly string[] ExcludedNames =
    [
        ..Enumerable.Range(1, 11).Select(i => $"Den of Evil {i}"),
        ..Enumerable.Range(1, 3).Select(i => $"Seed of Annihilation {i}"),
        ..Enumerable.Range(1, 26).Select(i => $"godad_swamp_monster{i}"),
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
    public void Production_town_zones_only_primeval_isle_may_omit_taxById()
    {
        const string primeval = "Primeval Isle (Town Zone)";
        string path = Path.Combine(RepoRoot(), "data", "zone-types.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var missingTax = new List<string>();
        foreach (var z in doc.RootElement.GetProperty("zones").EnumerateArray())
        {
            if (z.GetProperty("type").GetString() != "TownZone")
                continue;
            var stats = z.GetProperty("stats");
            if (stats.TryGetProperty("default_enabled", out var en)
                && en.GetString()?.Equals("false", StringComparison.OrdinalIgnoreCase) == true)
                continue;
            if (!stats.TryGetProperty("taxById", out _))
                missingTax.Add(z.GetProperty("name").GetString() ?? "");
        }

        Assert.Equal([primeval], missingTax.OrderBy(n => n, StringComparer.Ordinal).ToArray());
    }

    [Fact]
    public void Boss_zone_with_partial_oust_stats_still_registers_shape()
    {
        var registry = ZoneTypeRegistry.Parse("""
            {"zones":[{"type":"BossZone","name":"bad boss","shape":"Cuboid","minZ":0,"maxZ":100,
            "nodes":[[0,0],[1,1]],"stats":{"oustX":"1"}}]}
            """);
        Assert.Equal(1, registry.CountOf("BossZone"));
    }

    [Fact]
    public void Valakas_boss_zone_loads_without_oust_stats()
    {
        var registry = ZoneTypeRegistry.Parse("""
            {"zones":[{"type":"BossZone","name":"Valakas Boss","shape":"NPoly","minZ":-2572,"maxZ":5428,
            "nodes":[[196866,-130845],[229289,-130860],[229176,-98508],[196880,-98498]],
            "stats":{"InvadeTime":"1800000"},"id":110010}]}
            """);
        Assert.Equal(1, registry.CountOf("BossZone"));
    }

    [Fact]
    public void Production_boss_zones_match_pinned_acis_boss_zone_xml()
    {
        string root = RepoRoot();
        string jsonPath = Path.Combine(root, "data", "zone-types.json");
        string xmlPath = Path.Combine(root, "ref", "acis-382-stable", "data", "xml", "zones", "BossZone.xml");
        using var doc = JsonDocument.Parse(File.ReadAllText(jsonPath));
        var fineage = doc.RootElement.GetProperty("zones").EnumerateArray()
            .Where(z => z.GetProperty("type").GetString() == "BossZone")
            .ToDictionary(z => z.GetProperty("id").GetInt32());

        Assert.Equal(18, fineage.Count);
        for (int id = 110_000; id <= 110_017; id++)
            Assert.True(fineage.ContainsKey(id), $"missing BossZone id={id}");

        string xmlText = File.ReadAllText(xmlPath);
        var acis = XDocument.Parse(xmlText).Root!.Elements("zone").ToDictionary(z => (int)z.Attribute("id")!);

        foreach (var (id, row) in fineage.OrderBy(kv => kv.Key))
        {
            Assert.True(acis.TryGetValue(id, out var zone), $"aCis xml missing id={id}");
            Assert.Equal("BossZone", row.GetProperty("type").GetString());
            Assert.Equal(zone.Attribute("shape")!.Value, row.GetProperty("shape").GetString());
            Assert.Equal(int.Parse(zone.Attribute("minZ")!.Value), row.GetProperty("minZ").GetInt32());
            Assert.Equal(int.Parse(zone.Attribute("maxZ")!.Value), row.GetProperty("maxZ").GetInt32());

            string expectedName = AcisBossZoneCommentName(xmlText, id);
            Assert.Equal(expectedName, row.GetProperty("name").GetString());

            var jsonNodes = row.GetProperty("nodes").EnumerateArray()
                .Select(n => (n[0].GetInt32(), n[1].GetInt32())).ToArray();
            var xmlNodes = zone.Elements("node")
                .Select(n => (int.Parse(n.Attribute("x")!.Value), int.Parse(n.Attribute("y")!.Value))).ToArray();
            Assert.Equal(xmlNodes, jsonNodes);

            var xmlStats = zone.Elements("stat").ToDictionary(s => s.Attribute("name")!.Value, s => s.Attribute("val")!.Value);
            var jsonStats = row.GetProperty("stats").EnumerateObject().ToDictionary(p => p.Name, p => p.Value.GetString() ?? "");

            foreach (var key in new[] { "InvadeTime", "oustX", "oustY", "oustZ" })
            {
                if (xmlStats.TryGetValue(key, out var xmlVal))
                    Assert.True(jsonStats.TryGetValue(key, out var jsonVal) && jsonVal == xmlVal, $"id={id} stat {key}");
                else
                    Assert.False(jsonStats.ContainsKey(key), $"id={id} unexpected stat {key}");
            }

            bool oustAny = jsonStats.ContainsKey("oustX") || jsonStats.ContainsKey("oustY") || jsonStats.ContainsKey("oustZ");
            if (oustAny)
            {
                Assert.True(jsonStats.ContainsKey("oustX") && jsonStats.ContainsKey("oustY") && jsonStats.ContainsKey("oustZ"),
                    $"id={id} partial oust stats");
            }

            if (id is 110_010 or 110_012)
                Assert.False(jsonStats.ContainsKey("default_enabled"));
            else
                Assert.Equal("false", jsonStats.GetValueOrDefault("default_enabled"));
        }
    }

    static string AcisBossZoneCommentName(string xmlText, int zoneId)
    {
        string marker = $"""id="{zoneId}" """;
        int i = xmlText.IndexOf(marker, StringComparison.Ordinal);
        Assert.True(i >= 0, $"zone id={zoneId} not in aCis xml");
        int commentStart = xmlText.IndexOf("<!--", i, StringComparison.Ordinal);
        Assert.True(commentStart >= 0 && commentStart < i + 200, $"name comment for id={zoneId}");
        int commentEnd = xmlText.IndexOf("-->", commentStart, StringComparison.Ordinal);
        return xmlText[(commentStart + 4)..commentEnd].Trim();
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