using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped Human 1st-class transfer quests (Q401–Q405) under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuClassTransferQuestHtmlL10nTests
{
    static readonly string[] ShippedHumanClassTransferQuestFolders =
    [
        "00401_path_of_the_warrior",
        "00402_path_of_the_human_knight",
        "00403_path_of_the_rogue",
        "00404_path_of_the_human_wizard",
        "00405_path_of_the_cleric",
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_human_class_transfer_quest_Russian_page_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruQuestRoot = Path.Combine(dataRoot, "l10n", "ru", "html", "quests");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string folder in ShippedHumanClassTransferQuestFolders)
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
    public void Russian_path_of_the_warrior_and_human_knight_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string warriorKey = "html/quests/00401_path_of_the_warrior/30010-01.htm";
        string warriorEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00401_path_of_the_warrior/30010-01.htm"));
        Assert.True(l10n.TryExact("ru", warriorKey, out _));
        Assert.Contains("Лиги воинов", pages.Document("ru", warriorKey, warriorEn), StringComparison.Ordinal);

        const string knightKey = "html/quests/00402_path_of_the_human_knight/30417-05.htm";
        string knightEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00402_path_of_the_human_knight/30417-05.htm"));
        Assert.Contains("испытание оруженосца", pages.Document("ru", knightKey, knightEn), StringComparison.OrdinalIgnoreCase);
    }
}