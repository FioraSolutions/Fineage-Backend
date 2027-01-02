using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped Orc and Dwarf 1st-class transfer quests (Q414–Q418) under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuOrcDwarfClassTransferQuestHtmlL10nTests
{
    static readonly string[] ShippedOrcDwarfClassTransferQuestFolders =
    [
        "00414_path_of_the_orc_raider",
        "00415_path_of_the_orc_monk",
        "00416_path_of_the_orc_shaman",
        "00417_path_of_the_scavenger",
        "00418_path_of_the_artisan",
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_orc_dwarf_class_transfer_quest_Russian_page_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruQuestRoot = Path.Combine(dataRoot, "l10n", "ru", "html", "quests");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string folder in ShippedOrcDwarfClassTransferQuestFolders)
        {
            string enDir = Path.Combine(dataRoot, "quests", folder);
            if (!Directory.Exists(enDir))
            {
                failures.Add($"{folder}: missing English quest folder");
                continue;
            }

            foreach (string enPath in Directory.EnumerateFiles(enDir, "*.htm"))
            {
                string fileName = Path.GetFileName(enPath);
                string relative = $"quests/{folder}/{fileName}";
                string key = "html/" + relative;
                string ruPath = Path.Combine(ruQuestRoot, folder, fileName);
                if (!File.Exists(ruPath))
                {
                    failures.Add($"{relative}: missing Russian file");
                    continue;
                }

                if (!l10n.TryExact("ru", key, out string russian))
                {
                    failures.Add($"{relative}: missing ru catalog entry");
                    continue;
                }

                string englishBody = File.ReadAllText(enPath);
                if (!HtmlL10nMarkup.BypassActions(englishBody).SequenceEqual(HtmlL10nMarkup.BypassActions(russian)))
                    failures.Add($"{relative}: bypass actions differ");
                if (!HtmlL10nMarkup.PlaceholderTokens(englishBody).SequenceEqual(HtmlL10nMarkup.PlaceholderTokens(russian)))
                    failures.Add($"{relative}: placeholders differ");

                string resolved = pages.Document("ru", key, englishBody);
                if (!string.Equals(russian, resolved, StringComparison.Ordinal))
                    failures.Add($"{relative}: LocalizedHtml document mismatch");
            }
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    [Fact]
    public void Russian_orc_raider_and_scavenger_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string raiderKey = "html/quests/00414_path_of_the_orc_raider/30570-01.htm";
        string raiderEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00414_path_of_the_orc_raider/30570-01.htm"));
        Assert.True(l10n.TryExact("ru", raiderKey, out _));
        Assert.Contains("налётчик", pages.Document("ru", raiderKey, raiderEn), StringComparison.OrdinalIgnoreCase);

        const string scavengerKey = "html/quests/00417_path_of_the_scavenger/30524-01.htm";
        string scavengerEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00417_path_of_the_scavenger/30524-01.htm"));
        Assert.Contains("собирател", pages.Document("ru", scavengerKey, scavengerEn), StringComparison.OrdinalIgnoreCase);
    }
}