using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Shipped Russian HTML under <c>data/l10n/ru/html</c> must keep wire tokens identical to English.
/// </summary>
public sealed class RuStarterHtmlL10nTests
{
    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }

    [Fact]
    public void Every_shipped_Russian_html_page_matches_English_bypass_and_placeholders()
    {
        string ruHtmlRoot = Path.Combine(DataRoot(), "l10n", "ru", "html");
        if (!Directory.Exists(ruHtmlRoot))
            return;

        var log = new ListLocalizationLog();
        var l10n = LocalizationCatalog.Load(DataRoot(), log);
        var english = NpcHtmlCatalog.LoadDefault();
        var pages = new LocalizedHtml(l10n, english);
        var failures = new List<string>();

        foreach (string path in Directory.EnumerateFiles(ruHtmlRoot, "*.htm", SearchOption.AllDirectories)
                     .Concat(Directory.EnumerateFiles(ruHtmlRoot, "*.html", SearchOption.AllDirectories)))
        {
            string relative = Path.GetRelativePath(ruHtmlRoot, path).Replace('\\', '/');
            string key = "html/" + relative;
            if (!l10n.TryExact("ru", key, out string russian))
                continue;

            string? englishBody = TryReadEnglishSource(DataRoot(), pages, relative);
            if (englishBody == null)
            {
                failures.Add($"{relative}: no English source");
                continue;
            }

            if (!HtmlL10nMarkup.BypassActions(englishBody).SequenceEqual(HtmlL10nMarkup.BypassActions(russian)))
                failures.Add($"{relative}: bypass actions differ");
            if (!HtmlL10nMarkup.PlaceholderTokens(englishBody).SequenceEqual(HtmlL10nMarkup.PlaceholderTokens(russian)))
                failures.Add($"{relative}: placeholders differ");
        }

        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
    }

    static string? TryReadEnglishSource(string dataRoot, LocalizedHtml pages, string relative)
    {
        if (relative.StartsWith("quests/", StringComparison.OrdinalIgnoreCase))
        {
            string path = Path.Combine(dataRoot, relative.Replace('/', Path.DirectorySeparatorChar));
            return File.Exists(path) ? File.ReadAllText(path) : null;
        }

        return pages.File("en", relative);
    }

    static (LocalizationCatalog L10n, LocalizedHtml Pages) LoadRuPages()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        var english = NpcHtmlCatalog.LoadDefault();
        return (l10n, new LocalizedHtml(l10n, english));
    }

    static void AssertRuNpcPageMatchesShipped(
        LocalizationCatalog l10n,
        LocalizedHtml pages,
        string npcType,
        int npcId,
        int chatPage,
        string relativeKey)
    {
        Assert.True(l10n.TryExact("ru", relativeKey, out string shippedRu), relativeKey);
        string english = pages.ReadNpc("en", npcType, npcId, chatPage);
        string russian = pages.ReadNpc("ru", npcType, npcId, chatPage);
        Assert.Equal(shippedRu, russian);
        Assert.Equal(HtmlL10nMarkup.BypassActions(english), HtmlL10nMarkup.BypassActions(russian));
        Assert.Equal(HtmlL10nMarkup.PlaceholderTokens(english), HtmlL10nMarkup.PlaceholderTokens(russian));
    }

    static void AssertRuQuestPageMatchesShipped(
        LocalizationCatalog l10n,
        LocalizedHtml pages,
        string dataRoot,
        string questRelative)
    {
        string key = "html/" + questRelative;
        Assert.True(l10n.TryExact("ru", key, out string shippedRu), key);
        string englishPath = Path.Combine(dataRoot, questRelative.Replace('/', Path.DirectorySeparatorChar));
        string englishBody = File.ReadAllText(englishPath);
        string russian = pages.Document("ru", key, englishBody);
        Assert.Equal(shippedRu, russian);
        Assert.Equal(HtmlL10nMarkup.BypassActions(englishBody), HtmlL10nMarkup.BypassActions(russian));
        Assert.Equal(HtmlL10nMarkup.PlaceholderTokens(englishBody), HtmlL10nMarkup.PlaceholderTokens(russian));
    }

    [Fact]
    public void Russian_human_mystic_talking_island_pages_resolve()
    {
        var (l10n, pages) = LoadRuPages();
        string dataRoot = DataRoot();
        AssertRuNpcPageMatchesShipped(l10n, pages, "Folk", 30017, 0, "html/default/30017.htm");
        AssertRuQuestPageMatchesShipped(
            l10n,
            pages,
            dataRoot,
            "quests/00999_t0_tutorial/30017-first_talk-000.htm");
        Assert.Contains("Галлинт", pages.ReadNpc("ru", "Folk", 30017, 0), StringComparison.Ordinal);
    }

    [Fact]
    public void Russian_elf_starter_village_npc_and_tutorial_pages_resolve()
    {
        var (l10n, pages) = LoadRuPages();
        string dataRoot = DataRoot();
        AssertRuNpcPageMatchesShipped(l10n, pages, "Folk", 30370, 0, "html/default/30370.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Folk", 30599, 0, "html/default/30599.htm");
        AssertRuQuestPageMatchesShipped(
            l10n,
            pages,
            dataRoot,
            "quests/00999_t0_tutorial/30370-first_talk-010.htm");
        Assert.Contains("Нерупа", pages.ReadNpc("ru", "Folk", 30370, 0), StringComparison.Ordinal);
    }

    [Fact]
    public void Russian_dark_elf_starter_village_npc_and_tutorial_pages_resolve()
    {
        var (l10n, pages) = LoadRuPages();
        string dataRoot = DataRoot();
        AssertRuNpcPageMatchesShipped(l10n, pages, "Folk", 30600, 0, "html/default/30600.htm");
        AssertRuQuestPageMatchesShipped(
            l10n,
            pages,
            dataRoot,
            "quests/00999_t0_tutorial/30129-first_talk-015.htm");
        Assert.Contains("Митреэл", pages.Document(
            "ru",
            "html/quests/00999_t0_tutorial/30129-first_talk-015.htm",
            File.ReadAllText(Path.Combine(dataRoot, "quests/00999_t0_tutorial/30129-first_talk-015.htm"))),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Russian_orc_starter_village_npc_and_tutorial_pages_resolve()
    {
        var (l10n, pages) = LoadRuPages();
        string dataRoot = DataRoot();
        AssertRuNpcPageMatchesShipped(l10n, pages, "Folk", 30601, 0, "html/default/30601.htm");
        AssertRuQuestPageMatchesShipped(
            l10n,
            pages,
            dataRoot,
            "quests/00999_t0_tutorial/30573-first_talk-020.htm");
        Assert.Contains("Вулькус", pages.Document(
            "ru",
            "html/quests/00999_t0_tutorial/30573-first_talk-020.htm",
            File.ReadAllText(Path.Combine(dataRoot, "quests/00999_t0_tutorial/30573-first_talk-020.htm"))),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Russian_dwarf_starter_village_npc_and_tutorial_pages_resolve()
    {
        var (l10n, pages) = LoadRuPages();
        string dataRoot = DataRoot();
        AssertRuNpcPageMatchesShipped(l10n, pages, "Folk", 30602, 0, "html/default/30602.htm");
        AssertRuQuestPageMatchesShipped(
            l10n,
            pages,
            dataRoot,
            "quests/00999_t0_tutorial/30528-first_talk-025.htm");
        Assert.Contains("Лаферон", pages.Document(
            "ru",
            "html/quests/00999_t0_tutorial/30528-first_talk-025.htm",
            File.ReadAllText(Path.Combine(dataRoot, "quests/00999_t0_tutorial/30528-first_talk-025.htm"))),
            StringComparison.Ordinal);
    }

    [Fact]
    public void Russian_gludin_gludio_dion_giran_hub_service_pages_resolve()
    {
        var (l10n, pages) = LoadRuPages();

        AssertRuNpcPageMatchesShipped(l10n, pages, "Teleporter", 30320, 0, "html/teleporter/30320.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Warehouse", 30316, 0, "html/warehouse/30316.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Trainer", 30317, 0, "html/trainer/30317.htm");
        Assert.Contains("Рихлин", pages.ReadNpc("ru", "Teleporter", 30320, 0), StringComparison.Ordinal);
        Assert.Contains("Клуто", pages.ReadNpc("ru", "Trainer", 30317, 0), StringComparison.Ordinal);

        AssertRuNpcPageMatchesShipped(l10n, pages, "Teleporter", 30256, 0, "html/teleporter/30256.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Warehouse", 30255, 0, "html/warehouse/30255.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Trainer", 30298, 0, "html/trainer/30298.htm");
        Assert.Contains("Белла", pages.ReadNpc("ru", "Teleporter", 30256, 0), StringComparison.Ordinal);
        Assert.Contains("Хапрок", pages.ReadNpc("ru", "Warehouse", 30255, 0), StringComparison.Ordinal);
        Assert.Contains("Пинтер", pages.ReadNpc("ru", "Trainer", 30298, 0), StringComparison.Ordinal);

        AssertRuNpcPageMatchesShipped(l10n, pages, "Teleporter", 30059, 0, "html/teleporter/30059.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Warehouse", 30057, 0, "html/warehouse/30057.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Trainer", 30458, 0, "html/trainer/30458.htm");
        Assert.Contains("Триша", pages.ReadNpc("ru", "Teleporter", 30059, 0), StringComparison.Ordinal);
        Assert.Contains("Альдо", pages.ReadNpc("ru", "Warehouse", 30057, 0), StringComparison.Ordinal);
        Assert.Contains("Поитан", pages.ReadNpc("ru", "Trainer", 30458, 0), StringComparison.Ordinal);

        AssertRuNpcPageMatchesShipped(l10n, pages, "Teleporter", 30080, 0, "html/teleporter/30080.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Warehouse", 30083, 0, "html/warehouse/30083.htm");
        AssertRuNpcPageMatchesShipped(l10n, pages, "Trainer", 30300, 0, "html/trainer/30300.htm");
        Assert.Contains("Кларисса", pages.ReadNpc("ru", "Teleporter", 30080, 0), StringComparison.Ordinal);
        Assert.Contains("Почи", pages.ReadNpc("ru", "Warehouse", 30083, 0), StringComparison.Ordinal);
        Assert.Contains("Пушкин", pages.ReadNpc("ru", "Trainer", 30300, 0), StringComparison.Ordinal);
    }
}