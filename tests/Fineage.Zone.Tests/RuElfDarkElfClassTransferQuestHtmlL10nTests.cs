using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped Elf and Dark Elf 1st-class transfer quests (Q406–Q413) under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuElfDarkElfClassTransferQuestHtmlL10nTests
{
    static readonly string[] ShippedElfDarkElfClassTransferQuestFolders =
    [
        "00406_path_of_the_elven_knight",
        "00407_path_of_the_elven_scout",
        "00408_path_of_the_elven_wizard",
        "00409_path_of_the_elven_oracle",
        "00410_path_of_the_palus_knight",
        "00411_path_of_the_assassin",
        "00412_path_of_the_dark_wizard",
        "00413_path_of_the_shillien_oracle",
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_elf_dark_elf_class_transfer_quest_Russian_page_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruQuestRoot = Path.Combine(dataRoot, "l10n", "ru", "html", "quests");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string folder in ShippedElfDarkElfClassTransferQuestFolders)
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
    public void Russian_elven_knight_and_palus_knight_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string knightKey = "html/quests/00406_path_of_the_elven_knight/30327-talk-000.htm";
        string knightEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00406_path_of_the_elven_knight/30327-talk-000.htm"));
        Assert.True(l10n.TryExact("ru", knightKey, out _));
        Assert.Contains("эльфийским рыцарем", pages.Document("ru", knightKey, knightEn), StringComparison.Ordinal);

        const string palusKey = "html/quests/00410_path_of_the_palus_knight/30329-01.htm";
        string palusEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00410_path_of_the_palus_knight/30329-01.htm"));
        Assert.Contains("палус-рыцар", pages.Document("ru", palusKey, palusEn), StringComparison.OrdinalIgnoreCase);
    }
}