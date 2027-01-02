using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped 2nd-class trial quests Q224–Q227 under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuSecondClassQ224Q227QuestHtmlL10nTests
{
    static readonly string[] ShippedSecondClassTrialQuestFolders =
    [
        "00224_test_of_sagittarius",
        "00225_test_of_the_searcher",
        "00226_test_of_the_healer",
        "00227_test_of_the_reformer",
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
    public void Russian_sagittarius_and_reformer_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string sagKey = "html/quests/00224_test_of_sagittarius/30702-03.htm";
        string sagEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00224_test_of_sagittarius/30702-03.htm"));
        Assert.True(l10n.TryExact("ru", sagKey, out _));
        Assert.Contains("Стрел", pages.Document("ru", sagKey, sagEn), StringComparison.OrdinalIgnoreCase);

        const string reformKey = "html/quests/00227_test_of_the_reformer/30118-03.htm";
        string reformEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00227_test_of_the_reformer/30118-03.htm"));
        Assert.Contains("реформ", pages.Document("ru", reformKey, reformEn), StringComparison.OrdinalIgnoreCase);
    }
}