using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped 3rd-class saga quests Q070–Q077 under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuSagaQ070Q077QuestHtmlL10nTests
{
    static readonly string[] ShippedSagaQuestFolders =
    [
        "00070_saga_of_the_phoenix_knight",
        "00071_saga_of_evas_templar",
        "00072_saga_of_the_sword_muse",
        "00073_saga_of_the_duelist",
        "00074_saga_of_the_dreadnought",
        "00075_saga_of_the_titan",
        "00076_saga_of_the_grand_khavatari",
        "00077_saga_of_the_dominator",
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_saga_quest_Russian_page_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruQuestRoot = Path.Combine(dataRoot, "l10n", "ru", "html", "quests");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string folder in ShippedSagaQuestFolders)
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
    public void Russian_phoenix_knight_and_duelist_samples_use_saga_terminology()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string phoenixKey = "html/quests/00070_saga_of_the_phoenix_knight/5-01.htm";
        string phoenixEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00070_saga_of_the_phoenix_knight/5-01.htm"));
        Assert.True(l10n.TryExact("ru", phoenixKey, out _));
        Assert.Contains("Скрижаль", pages.Document("ru", phoenixKey, phoenixEn), StringComparison.Ordinal);

        const string duelistKey = "html/quests/00073_saga_of_the_duelist/4-010.htm";
        string duelistEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00073_saga_of_the_duelist/4-010.htm"));
        Assert.Contains("Дуэлянт", pages.Document("ru", duelistKey, duelistEn), StringComparison.OrdinalIgnoreCase);
    }
}