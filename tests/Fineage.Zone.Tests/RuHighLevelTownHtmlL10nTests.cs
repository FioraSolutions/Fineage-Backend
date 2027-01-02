using System.Text.Json;
using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for mid/high-level town service NPCs (Oren, Aden, Heine, Goddard, Rune, Schuttgart).
/// </summary>
public sealed class RuHighLevelTownHtmlL10nTests
{
    static readonly (int Gatekeeper, int Warehouse, int Blacksmith, string TownLabel)[] Towns =
    [
        (30177, 30182, 30678, "Oren"),
        (30848, 30843, 30846, "Aden"),
        (30899, 30895, 30898, "Heine"),
        (31275, 31267, 31271, "Goddard"),
        (31320, 31311, 31316, "Rune"),
        (31964, 31956, 31960, "Schuttgart"),
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Russian_strings_json_has_the_same_keys_as_English()
    {
        string enPath = Path.Combine(DataRoot(), "l10n", "en", "strings.json");
        string ruPath = Path.Combine(DataRoot(), "l10n", "ru", "strings.json");
        var en = ReadKeys(enPath);
        var ru = ReadKeys(ruPath);
        var missingInRu = en.Except(ru, StringComparer.Ordinal).OrderBy(static k => k, StringComparer.Ordinal).ToList();
        var extraInRu = ru.Except(en, StringComparer.Ordinal).OrderBy(static k => k, StringComparer.Ordinal).ToList();
        Assert.True(missingInRu.Count == 0, "missing in ru: " + string.Join(", ", missingInRu));
        Assert.True(extraInRu.Count == 0, "extra in ru: " + string.Join(", ", extraInRu));
    }

    static HashSet<string> ReadKeys(string path)
    {
        using var doc = JsonDocument.Parse(File.ReadAllText(path));
        Assert.Equal(JsonValueKind.Object, doc.RootElement.ValueKind);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in doc.RootElement.EnumerateObject())
        {
            Assert.Equal(JsonValueKind.String, property.Value.ValueKind);
            keys.Add(property.Name);
        }

        return keys;
    }

    [Fact]
    public void High_level_town_Russian_html_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruHtmlRoot = Path.Combine(dataRoot, "l10n", "ru", "html");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string relative in HighLevelTownHtmlRelatives())
        {
            string key = "html/" + relative;
            if (!l10n.TryExact("ru", key, out string russian))
            {
                failures.Add($"{relative}: missing ru catalog entry");
                continue;
            }

            string? englishBody = pages.File("en", relative);
            if (englishBody == null)
            {
                failures.Add($"{relative}: no English source");
                continue;
            }

            if (!HtmlL10nMarkup.BypassActions(englishBody).SequenceEqual(HtmlL10nMarkup.BypassActions(russian)))
                failures.Add($"{relative}: bypass actions differ");
            if (!HtmlL10nMarkup.PlaceholderTokens(englishBody).SequenceEqual(HtmlL10nMarkup.PlaceholderTokens(russian)))
                failures.Add($"{relative}: placeholders differ");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    static IEnumerable<string> HighLevelTownHtmlRelatives()
    {
        int[] ids =
        [
            30177, 30848, 30899, 31275, 31320, 31964,
            30182, 30183, 30843, 30844, 30895, 30896,
            31267, 31268, 31270, 31311, 31312, 31313, 31315,
            31956, 31957, 31959,
            30678, 30846, 30898, 31271, 31316, 31960,
        ];

        foreach (string folder in new[] { "teleporter", "warehouse", "trainer" })
        {
            string dir = Path.Combine(DataRoot(), "html", folder);
            foreach (string path in Directory.GetFiles(dir, "*.htm"))
            {
                string name = Path.GetFileName(path);
                if (ids.Any(id => name.StartsWith(id.ToString(), StringComparison.Ordinal)))
                    yield return $"{folder}/{name}";
            }
        }
    }

    [Theory]
    [MemberData(nameof(TownCases))]
    public void Russian_town_service_npcs_resolve(int gatekeeper, int warehouse, int blacksmith, string townLabel)
    {
        var (l10n, pages) = LoadRuPages();
        AssertRuNpcPageMatchesShipped(l10n, pages, "Teleporter", gatekeeper, 0, $"html/teleporter/{gatekeeper}.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Warehouse", warehouse, 0, $"html/warehouse/{warehouse}.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Trainer", blacksmith, 0, $"html/trainer/{blacksmith}.htm");
        Assert.Contains("Хранитель Портала", pages.ReadNpc("ru", "Teleporter", gatekeeper, 0), StringComparison.Ordinal);
        Assert.DoesNotContain("Gatekeeper", pages.ReadNpc("ru", "Teleporter", gatekeeper, 0), StringComparison.OrdinalIgnoreCase);
        _ = townLabel;
    }

    public static TheoryData<int, int, int, string> TownCases()
    {
        var data = new TheoryData<int, int, int, string>();
        foreach (var row in Towns)
            data.Add(row.Gatekeeper, row.Warehouse, row.Blacksmith, row.TownLabel);
        return data;
    }

    static (LocalizationCatalog L10n, LocalizedHtml Pages) LoadRuPages()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        return (l10n, new LocalizedHtml(l10n, english));
    }

    static void AssertRuNpcPageMatchesShipped(
        LocalizationCatalog l10n,
        LocalizedHtml pages,
        string npcType,
        int npcId,
        int chatPage,
        string relativeKey)
    {
        Assert.True(l10n.TryExact("ru", relativeKey, out string shippedRu), relativeKey);
        string english = pages.ReadNpc("en", npcType, npcId, chatPage);
        string russian = pages.ReadNpc("ru", npcType, npcId, chatPage);
        Assert.Equal(shippedRu, russian);
        Assert.Equal(HtmlL10nMarkup.BypassActions(english), HtmlL10nMarkup.BypassActions(russian));
        Assert.Equal(HtmlL10nMarkup.PlaceholderTokens(english), HtmlL10nMarkup.PlaceholderTokens(russian));
    }
}