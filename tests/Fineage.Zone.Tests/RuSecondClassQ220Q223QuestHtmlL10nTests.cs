using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped 2nd-class trial quests Q220–Q223 under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuSecondClassQ220Q223QuestHtmlL10nTests
{
    static readonly string[] ShippedSecondClassTrialQuestFolders =
    [
        "00220_testimony_of_glory",
        "00221_testimony_of_prosperity",
        "00222_test_of_the_duelist",
        "00223_test_of_the_champion",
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
    public void Russian_testimony_of_glory_and_duelist_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string gloryKey = "html/quests/00220_testimony_of_glory/30501-03.htm";
        string gloryEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00220_testimony_of_glory/30501-03.htm"));
        Assert.True(l10n.TryExact("ru", gloryKey, out _));
        Assert.Contains("слав", pages.Document("ru", gloryKey, gloryEn), StringComparison.OrdinalIgnoreCase);

        const string duelistKey = "html/quests/00222_test_of_the_duelist/30623-03.htm";
        string duelistEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00222_test_of_the_duelist/30623-03.htm"));
        Assert.Contains("дуэлист", pages.Document("ru", duelistKey, duelistEn), StringComparison.OrdinalIgnoreCase);
    }
}