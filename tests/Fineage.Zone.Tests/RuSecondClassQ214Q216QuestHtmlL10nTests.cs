using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped second-class transfer trials Q214–Q216 under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuSecondClassQ214Q216QuestHtmlL10nTests
{
    static readonly string[] ShippedSecondClassTrialFolders =
    [
        "00214_trial_of_the_scholar",
        "00215_trial_of_the_pilgrim",
        "00216_trial_of_the_guildsman",
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_second_class_trial_Russian_page_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruQuestRoot = Path.Combine(dataRoot, "l10n", "ru", "html", "quests");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string folder in ShippedSecondClassTrialFolders)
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
    public void Russian_trial_of_scholar_pilgrim_and_guildsman_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string scholarKey = "html/quests/00214_trial_of_the_scholar/30461-03.htm";
        string scholarEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00214_trial_of_the_scholar/30461-03.htm"));
        Assert.True(l10n.TryExact("ru", scholarKey, out _));
        Assert.Contains("Испытание учёного", pages.Document("ru", scholarKey, scholarEn), StringComparison.Ordinal);

        const string pilgrimKey = "html/quests/00215_trial_of_the_pilgrim/30648-02.htm";
        string pilgrimEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00215_trial_of_the_pilgrim/30648-02.htm"));
        Assert.Contains("Испытание паломника", pages.Document("ru", pilgrimKey, pilgrimEn), StringComparison.OrdinalIgnoreCase);

        const string guildsmanKey = "html/quests/00216_trial_of_the_guildsman/30103-01.htm";
        string guildsmanEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00216_trial_of_the_guildsman/30103-01.htm"));
        Assert.Contains("гильдии", pages.Document("ru", guildsmanKey, guildsmanEn), StringComparison.OrdinalIgnoreCase);
    }
}