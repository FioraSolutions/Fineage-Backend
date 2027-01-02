using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped 3rd-class saga quests Q078–Q085 under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuSagaQ078Q085QuestHtmlL10nTests
{
    static readonly string[] ShippedSagaQuestFolders =
    [
        "00078_saga_of_the_doomcryer",
        "00079_saga_of_the_adventurer",
        "00080_saga_of_the_wind_rider",
        "00081_saga_of_the_ghost_hunter",
        "00082_saga_of_the_sagittarius",
        "00083_saga_of_the_moonlight_sentinel",
        "00084_saga_of_the_ghost_sentinel",
        "00085_saga_of_the_cardinal",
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
    public void Russian_doomcryer_and_cardinal_samples_use_saga_terminology()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string doomcryerKey = "html/quests/00078_saga_of_the_doomcryer/10-05.htm";
        string doomcryerEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00078_saga_of_the_doomcryer/10-05.htm"));
        Assert.True(l10n.TryExact("ru", doomcryerKey, out _));
        Assert.Contains("Скрижаль", pages.Document("ru", doomcryerKey, doomcryerEn), StringComparison.Ordinal);

        const string cardinalKey = "html/quests/00085_saga_of_the_cardinal/0-01.htm";
        string cardinalEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00085_saga_of_the_cardinal/0-01.htm"));
        Assert.Contains("Кардинал", pages.Document("ru", cardinalKey, cardinalEn), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Чёрн", pages.Document("ru", cardinalKey, cardinalEn), StringComparison.Ordinal);
    }
}