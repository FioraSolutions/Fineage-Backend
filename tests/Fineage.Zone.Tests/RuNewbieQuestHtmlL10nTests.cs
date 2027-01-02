using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Russian HTML for shipped newbie soulshot/spiritshot starter quests (Q008, Q101, Q104, Q105, Q107, Q258, Q263, Q291, Q303
/// and related folders already under <c>data/l10n/ru/html/quests</c>).
/// </summary>
public sealed class RuNewbieQuestHtmlL10nTests
{
    static readonly string[] ShippedNewbieSoulshotQuestFolders =
    [
        "00001_letters_of_love",
        "00002_what_women_want",
        "00003_will_the_seal_be_broken",
        "00004_long_live_the_pa_agrio_lord",
        "00005_miner_s_favor",
        "00006_step_into_the_future",
        "00007_a_trip_begins",
        "00008_an_adventure_begins",
        "00101_sword_of_solidarity",
        "00104_spirit_of_mirrors",
        "00105_skirmish_with_orcs",
        "00107_merciless_punishment",
        "00257_the_guard_is_busy",
        "00258_bring_wolf_pelts",
        "00260_orc_hunting",
        "00261_collector_s_dream",
        "00262_trade_with_the_ivory_tower",
        "00263_orc_subjugation",
        "00265_bonds_of_slavery",
        "00271_proof_of_valor",
        "00273_invaders_of_the_holy_land",
        "00291_revenge_of_the_redbonnet",
        "00303_collect_arrowheads",
    ];

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_newbie_soulshot_quest_Russian_page_matches_English_bypass_and_placeholders()
    {
        string dataRoot = DataRoot();
        string ruQuestRoot = Path.Combine(dataRoot, "l10n", "ru", "html", "quests");
        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string folder in ShippedNewbieSoulshotQuestFolders)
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
    public void Russian_sword_of_solidarity_and_spirit_of_mirrors_samples_resolve_with_natural_text()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);

        const string swordKey = "html/quests/00101_sword_of_solidarity/30008-talk-002.htm";
        string swordEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00101_sword_of_solidarity/30008-talk-002.htm"));
        Assert.True(l10n.TryExact("ru", swordKey, out _));
        Assert.Contains("Мечом единства", pages.Document("ru", swordKey, swordEn), StringComparison.Ordinal);

        const string mirrorsKey = "html/quests/00104_spirit_of_mirrors/30017-talk-001.htm";
        string mirrorsEn = File.ReadAllText(Path.Combine(dataRoot, "quests/00104_spirit_of_mirrors/30017-talk-001.htm"));
        Assert.Contains("Духа зеркал", pages.Document("ru", mirrorsKey, mirrorsEn), StringComparison.Ordinal);
    }
}