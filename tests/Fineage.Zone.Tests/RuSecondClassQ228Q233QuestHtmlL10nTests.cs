using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped 2nd-class trial quests Q228–Q233 under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuSecondClassQ228Q233QuestHtmlL10nTests
{
    static readonly string[] ShippedSecondClassTrialQuestFolders =
    [
        "00228_test_of_magus",
        "00229_test_of_witchcraft",
        "00230_test_of_the_summoner",
        "00231_test_of_the_maestro",
        "00232_test_of_the_lord",
        "00233_test_of_the_war_spirit",
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_second_class_trial_quest_Russian_page_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruQuestRoot = Path.Combine(dataRoot, "l10n", "ru", "html", "quests");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string folder in ShippedSecondClassTrialQuestFolders)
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
    public void Russian_magus_summoner_and_lord_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string magusKey = "html/quests/00228_test_of_magus/30629-03.htm";
        string magusEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00228_test_of_magus/30629-03.htm"));
        Assert.True(l10n.TryExact("ru", magusKey, out _));
        Assert.Contains("Испытание", pages.Document("ru", magusKey, magusEn), StringComparison.OrdinalIgnoreCase);

        const string summonerKey = "html/quests/00230_test_of_the_summoner/30634-03.htm";
        string summonerEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00230_test_of_the_summoner/30634-03.htm"));
        Assert.Contains("призывател", pages.Document("ru", summonerKey, summonerEn), StringComparison.OrdinalIgnoreCase);

        const string lordKey = "html/quests/00232_test_of_the_lord/30565-04.htm";
        string lordEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00232_test_of_the_lord/30565-04.htm"));
        Assert.Contains("Испытание Лорда", pages.Document("ru", lordKey, lordEn), StringComparison.Ordinal);
    }
}