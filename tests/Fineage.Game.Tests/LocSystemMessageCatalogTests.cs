using System.Globalization;
using System.Text.Json;
using Fineage.Game.L10n;
using Fineage.Game.Services;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class LocSystemMessageCatalogTests
{
    static string DataDirectoryPath()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    static int[] LoadMapRegionLocIds()
    {
        string path = Path.Combine(DataDirectoryPath(), MapRegionCatalog.FileName);
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        var ids = new HashSet<int>();
        foreach (var region in doc.RootElement.GetProperty("regions").EnumerateArray())
            ids.Add(region.GetProperty("locId").GetInt32());
        return ids.Order().ToArray();
    }

    [Fact]
    public void Every_map_region_locId_has_a_catalog_entry()
    {
        foreach (int id in LoadMapRegionLocIds())
            Assert.True(LocSystemMessageCatalog.Contains(id), $"missing catalog entry for map-regions locId {id}");
    }

    [Fact]
    public void English_strings_json_matches_catalog_templates()
    {
        string jsonPath = Path.Combine(DataDirectoryPath(), "l10n", "en", "strings.json");
        var table = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(jsonPath))!;

        foreach (int id in LocSystemMessageCatalog.MessageIds.Order())
        {
            string key = LocSystemMessageCatalog.L10nKey(id);
            Assert.True(table.TryGetValue(key, out string? row), $"missing strings.json key {key}");
            Assert.True(LocSystemMessageCatalog.TryGet(id, out var entry));
            Assert.Equal(entry.EnglishFormat, row);
        }
    }

    [Theory]
    [MemberData(nameof(AllCatalogEntries))]
    public void Formatted_line_has_correct_id_coords_and_no_placeholders(int id, int x, int y, int z, bool includesCoords)
    {
        Assert.True(LocSystemMessageCatalog.TryGet(id, out var entry));
        string text = LocSystemMessageCatalog.FormatEnglish(entry, x, y, z);
        Assert.DoesNotContain("$s1", text, StringComparison.Ordinal);
        Assert.DoesNotContain("{0}", text, StringComparison.Ordinal);
        if (includesCoords)
        {
            Assert.Contains(x.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);
            Assert.Contains(y.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);
            Assert.Contains(z.ToString(CultureInfo.InvariantCulture), text, StringComparison.Ordinal);
            int xi = text.IndexOf(x.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            int yi = text.IndexOf(y.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            int zi = text.IndexOf(z.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
            Assert.True(xi < yi && yi < zi, $"coordinates must appear X, Y, Z in order in: {text}");
        }
        else
            Assert.Equal(entry.EnglishFormat, text);
    }

    public static IEnumerable<object[]> AllCatalogEntries()
    {
        const int x = 11_111, y = 22_222, z = -33_333;
        foreach (int id in LocSystemMessageCatalog.MessageIds.Order())
        {
            LocSystemMessageCatalog.TryGet(id, out var entry);
            yield return [id, x, y, z, entry.IncludesCoordinates];
        }
    }

    [Fact]
    public void Negative_coordinates_use_minus_without_grouping()
    {
        Assert.True(LocSystemMessageCatalog.TryGet(910, out var entry));
        string text = LocSystemMessageCatalog.FormatEnglish(entry, -84_318, 244_579, -3_730);
        Assert.Equal(
            "Current location : -84318, 244579, -3730 (Near Talking Island Village)",
            text);
    }
}