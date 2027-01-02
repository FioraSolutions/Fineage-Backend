using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped 3rd-class saga quests Q086–Q093 under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuSagaQ086Q093QuestHtmlL10nTests
{
    static readonly string[] ShippedSagaQuestFolders =
    [
        "00086_saga_of_the_hierophant",
        "00087_saga_of_evas_saint",
        "00088_saga_of_the_archmage",
        "00089_saga_of_the_mystic_muse",
        "00090_saga_of_the_storm_screamer",
        "00091_saga_of_the_arcana_lord",
        "00092_saga_of_the_elemental_master",
        "00093_saga_of_the_spectral_master",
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
    public void Russian_hierophant_and_archmage_samples_use_saga_terminology()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string hierophantKey = "html/quests/00086_saga_of_the_hierophant/5-01.htm";
        string hierophantEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00086_saga_of_the_hierophant/5-01.htm"));
        Assert.True(l10n.TryExact("ru", hierophantKey, out _));
        Assert.Contains("Скрижаль", pages.Document("ru", hierophantKey, hierophantEn), StringComparison.Ordinal);

        const string archmageKey = "html/quests/00088_saga_of_the_archmage/0-09.htm";
        string archmageEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00088_saga_of_the_archmage/0-09.htm"));
        Assert.Contains("Архимаг", pages.Document("ru", archmageKey, archmageEn), StringComparison.OrdinalIgnoreCase);
    }
}