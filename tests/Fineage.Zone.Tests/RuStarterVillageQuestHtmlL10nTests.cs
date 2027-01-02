using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for starter and low-level village quests under <c>data/l10n/ru/html/quests</c>.
/// </summary>
public sealed class RuStarterVillageQuestHtmlL10nTests
{
    static readonly string[] ShippedStarterVillageQuestFolders =
    [
        "00009_into_the_city_of_humans",
        "00010_into_the_world",
        "00102_sea_of_spores_fever",
        "00103_spirit_of_craftsman",
        "00106_forgotten_truth",
        "00108_jumble_tumble_diamond_fuss",
        "00259_request_from_the_farm_owner",
        "00264_keen_claws",
        "00266_pleas_of_pixies",
        "00267_wrath_of_verdure",
        "00272_wrath_of_ancestors",
        "00274_skirmish_with_the_werewolves",
        "00275_dark_winged_spies",
        "00276_totem_of_the_hestui",
        "00277_gatekeeper_s_offering",
        "00292_brigands_sweep",
        "00293_the_hidden_veins",
        "00294_covert_business",
        "00295_dreaming_of_the_skies",
        "00296_tarantula_s_spider_silk",
        "00297_gatekeeper_s_favor",
        "00298_lizardmen_s_conspiracy",
        "00299_gather_ingredients_for_pie",
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_starter_village_quest_Russian_page_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruQuestRoot = Path.Combine(dataRoot, "l10n", "ru", "html", "quests");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string folder in ShippedStarterVillageQuestFolders)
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
    public void Russian_starter_village_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string orcTravelKey = "html/quests/00009_into_the_city_of_humans/30583-talk-000.htm";
        string orcTravelEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00009_into_the_city_of_humans/30583-talk-000.htm"));
        Assert.True(l10n.TryExact("ru", orcTravelKey, out _));
        Assert.Contains("Паагрио", pages.Document("ru", orcTravelKey, orcTravelEn), StringComparison.Ordinal);

        const string keenClawsKey = "html/quests/00264_keen_claws/30136-talk-001.htm";
        string keenClawsEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00264_keen_claws/30136-talk-001.htm"));
        Assert.Contains("волчьих когтей", pages.Document("ru", keenClawsKey, keenClawsEn), StringComparison.OrdinalIgnoreCase);

        const string gateOfferingKey = "html/quests/00277_gatekeeper_s_offering/30576-talk-000.htm";
        string gateOfferingEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00277_gatekeeper_s_offering/30576-talk-000.htm"));
        Assert.Contains("тотемного духа паука", pages.Document("ru", gateOfferingKey, gateOfferingEn), StringComparison.OrdinalIgnoreCase);
    }
}