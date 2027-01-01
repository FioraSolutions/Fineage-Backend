using System.Text.Json;
using System.Text.RegularExpressions;
using Fineage.Game;
using Fineage.Zone.Geo;
using Fineage.Zone.Simulation;
using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Tier B geodata manifest coverage (Refs FIN-1009). Rules mirror <c>scripts/gen-geodata-regions.py</c>.
/// </summary>
public sealed class GeodataRegionsCoverageTests
{
    public const int TierBTileCount = 103;

    static readonly Regex RegionName = new(@"^\d+_\d+$", RegexOptions.CultureInvariant);
    static readonly Regex FilenameTile = new(@"_(\d+)_(\d+)\.json$", RegexOptions.CultureInvariant);
    static readonly Regex WaterStem = new(@"^(\d+_\d+)_", RegexOptions.CultureInvariant);

    [Fact]
    public void Manifest_lists_103_unique_Tier_B_regions_with_valid_tile_bounds()
    {
        string dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("data directory not found");
        string manifestPath = Path.Combine(dataDir, GeoSettings.RegionsManifestFile);
        Assert.True(File.Exists(manifestPath), $"missing {manifestPath}");

        using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
        var root = doc.RootElement;
        Assert.Equal(2, root.GetProperty("version").GetInt32());
        Assert.Equal("B", root.GetProperty("tier").GetString());

        var names = root.GetProperty("regions").EnumerateArray()
            .Select(el => el.GetString() ?? throw new InvalidDataException("region entry must be a string"))
            .ToList();

        Assert.Equal(TierBTileCount, names.Count);
        Assert.Equal(names.Count, names.Distinct(StringComparer.Ordinal).Count());

        foreach (string name in names)
        {
            Assert.Matches(RegionName, name);
            var (tx, ty) = ParseTile(name);
            Assert.InRange(tx, 0, 31);
            Assert.InRange(ty, 0, 31);
        }
    }

    [Fact]
    public void Manifest_matches_enabled_world_and_swim_respawn_tiles()
    {
        string dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("data directory not found");
        var expected = CollectTierBTiles(dataDir);
        Assert.Equal(TierBTileCount, expected.Count);

        using var doc = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(dataDir, GeoSettings.RegionsManifestFile)));
        var manifest = doc.RootElement.GetProperty("regions").EnumerateArray()
            .Select(el => el.GetString()!)
            .ToList();

        Assert.Equal(expected, manifest);
    }

    [Fact]
    public void Every_enabled_spawn_coordinate_tile_is_in_the_manifest()
    {
        string dataDir = GameData.FindDataDirectory(AppContext.BaseDirectory)
            ?? throw new InvalidOperationException("data directory not found");
        var manifest = LoadManifestTileSet(dataDir);
        var spawns = SpawnCatalog.Load(dataDir);

        foreach (var map in spawns.Maps.Values.Where(m => m.Enabled))
        {
            foreach (var npc in map.Npcs)
            {
                string tile = TileName(npc.X, npc.Y);
                Assert.True(manifest.Contains(tile),
                    $"enabled spawn map '{map.MapId}' npc {npc.NpcId} at ({npc.X},{npc.Y}) needs geodata tile {tile}");
            }
        }
    }

    internal static List<string> CollectTierBTiles(string dataDir)
    {
        var baseTiles = CollectBaseTiles(dataDir);
        var respawnTiles = CollectRespawnTiles(dataDir);
        var waterStems = LoadWaterTileStems(dataDir);
        var tier = new HashSet<string>(baseTiles, StringComparer.Ordinal);
        foreach (string tile in respawnTiles)
        {
            if (baseTiles.Contains(tile) || waterStems.Contains(tile))
                tier.Add(tile);
        }

        var sorted = tier.OrderBy(static n => n, StringComparer.Ordinal).ToList();
        if (sorted.Count != TierBTileCount)
        {
            throw new InvalidOperationException(
                $"Tier B tile derivation produced {sorted.Count} tiles, expected {TierBTileCount}");
        }

        return sorted;
    }

    static HashSet<string> LoadManifestTileSet(string dataDir)
    {
        using var doc = JsonDocument.Parse(
            File.ReadAllText(Path.Combine(dataDir, GeoSettings.RegionsManifestFile)));
        return doc.RootElement.GetProperty("regions").EnumerateArray()
            .Select(el => el.GetString()!)
            .ToHashSet(StringComparer.Ordinal);
    }

    static HashSet<string> CollectBaseTiles(string dataDir)
    {
        var tiles = new HashSet<string>(StringComparer.Ordinal);
        string spawnsDir = Path.Combine(dataDir, SpawnCatalog.SpawnsDirectoryName);
        foreach (string path in Directory.EnumerateFiles(spawnsDir, "*.json").OrderBy(Path.GetFileName, StringComparer.Ordinal))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.TryGetProperty("enabled", out var en) && !en.GetBoolean())
                continue;

            var m = FilenameTile.Match(path);
            if (m.Success)
                tiles.Add($"{m.Groups[1].Value}_{m.Groups[2].Value}");

            if (!root.TryGetProperty("npcs", out var npcs))
                continue;
            foreach (var npc in npcs.EnumerateArray())
            {
                if (npc.TryGetProperty("x", out var x) && npc.TryGetProperty("y", out var y))
                    tiles.Add(TileName(x.GetInt32(), y.GetInt32()));
            }
        }

        string bossesPath = Path.Combine(dataDir, "raidbosses.json");
        if (File.Exists(bossesPath))
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(bossesPath));
            if (doc.RootElement.TryGetProperty("bosses", out var bosses))
            {
                foreach (var row in bosses.EnumerateArray())
                {
                    if (row.TryGetProperty("enabled", out var en) && !en.GetBoolean())
                        continue;
                    if (row.TryGetProperty("x", out var x) && row.TryGetProperty("y", out var y))
                        tiles.Add(TileName(x.GetInt32(), y.GetInt32()));
                }
            }
        }

        if (tiles.Count == 0)
            throw new InvalidOperationException("Tier B base tile set is empty");
        return tiles;
    }

    static HashSet<string> CollectRespawnTiles(string dataDir)
    {
        var tiles = new HashSet<string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "map-regions.json")));
        foreach (var region in doc.RootElement.GetProperty("regions").EnumerateArray())
        {
            if (!region.TryGetProperty("respawnPoints", out var points))
                continue;
            foreach (var pt in points.EnumerateArray())
                tiles.Add(TileName(pt.GetProperty("x").GetInt32(), pt.GetProperty("y").GetInt32()));
        }

        return tiles;
    }

    static HashSet<string> LoadWaterTileStems(string dataDir)
    {
        var stems = new HashSet<string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(File.ReadAllText(Path.Combine(dataDir, "water-zones.json")));
        foreach (var zone in doc.RootElement.EnumerateArray())
        {
            if (zone.TryGetProperty("name", out var nameEl) && nameEl.GetString() is { } name)
            {
                var m = WaterStem.Match(name);
                if (m.Success)
                    stems.Add(m.Groups[1].Value);
            }
        }

        return stems;
    }

    static string TileName(int worldX, int worldY)
    {
        int tx = FloorDiv(worldX, GridRegionPartition.MapTileSize) + GridRegionPartition.MapTileOffsetX;
        int ty = FloorDiv(worldY, GridRegionPartition.MapTileSize) + GridRegionPartition.MapTileOffsetY;
        return $"{tx}_{ty}";
    }

    static (int X, int Y) ParseTile(string name)
    {
        string[] parts = name.Split('_');
        return (int.Parse(parts[0]), int.Parse(parts[1]));
    }

    static int FloorDiv(int a, int b) => (int)Math.Floor((double)a / b);
}