using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.L10n;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class LocalizedHtmlTests
{
    [Fact]
    public void Each_player_gets_the_html_for_their_language()
    {
        var log = new ListLocalizationLog();
        var english = NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["merchant/30001.htm"] = "<html>en</html>",
            ["default/30001.htm"] = "<html>en-default</html>"
        });
        var catalog = LocalizationCatalog.FromTables(
            log,
            ("ru", new Dictionary<string, string> { ["html/merchant/30001.htm"] = "<html>ru</html>" }));
        var pages = new LocalizedHtml(catalog, english);

        Assert.Equal("<html>en</html>", pages.ReadNpc("en", "Merchant", 30001, 0));
        Assert.Equal("<html>ru</html>", pages.ReadNpc("ru", "Merchant", 30001, 0));
        Assert.Equal("<html>en</html>", pages.ReadNpc("de", "Merchant", 30001, 0));
        Assert.Equal([("fallback", "html/merchant/30001.htm", "de")], log.Events);
        Assert.Empty(log.Events.FindAll(e => e.Kind == "missing"));
    }

    [Fact]
    public void The_world_serves_each_session_its_own_page()
    {
        var log = new ListLocalizationLog();
        var english = NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["merchant/30001.htm"] = "<html>en-merchant</html>"
        });
        var catalog = LocalizationCatalog.FromTables(
            log,
            ("ru", new Dictionary<string, string> { ["html/merchant/30001.htm"] = "<html>ru-merchant</html>" }));
        var world = TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, html: english, localization: catalog, ledgerJournal: new MemoryLedgerJournal(), adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        var englishSession = new ZoneSession();
        englishSession.SetLanguage("en");
        var russianSession = new ZoneSession();
        russianSession.SetLanguage("ru");

        Assert.Equal("<html>en-merchant</html>", world.ReadNpcPage(englishSession.Language, "Merchant", 30001, 0));
        Assert.Equal("<html>ru-merchant</html>", world.ReadNpcPage(russianSession.Language, "Merchant", 30001, 0));
        Assert.Empty(log.Events);
    }

    [Fact]
    public void A_missing_english_page_is_an_error_naming_the_key()
    {
        var log = new ListLocalizationLog();
        var pages = new LocalizedHtml(LocalizationCatalog.Empty(log), NpcHtmlCatalog.Empty);
        Assert.Equal(NpcHtmlText.NothingToSay, pages.ReadNpc("en", "Guard", 30040, 0));
        Assert.Contains(log.Events, e => e.Kind == "missing" && e.Key == "html/guard/30040.htm" && e.Locale == "en");
    }

    [Fact]
    public void Russian_falls_back_to_english_when_the_ru_page_is_missing()
    {
        var log = new ListLocalizationLog();
        var english = NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["warehouse/30005.htm"] = "<html>en-warehouse</html>"
        });
        var catalog = LocalizationCatalog.FromTables(log, ("ru", new Dictionary<string, string>()));
        var pages = new LocalizedHtml(catalog, english);

        Assert.Equal("<html>en-warehouse</html>", pages.ReadNpc("ru", "Warehouse", 30005, 0));
        Assert.Equal([("fallback", "html/warehouse/30005.htm", "ru")], log.Events);
    }

    [Fact]
    public void Russian_page_preserves_bypass_actions_and_placeholders_from_English()
    {
        const string en = """
            <html><body>%npcname% <a action="bypass -h npc_%objectId%_Chat 1">next</a>
            <a action="bypass -h Quest Q00001_LettersOfLove">quest</a></body></html>
            """;
        const string ru = """
            <html><body>%npcname% <a action="bypass -h npc_%objectId%_Chat 1">далее</a>
            <a action="bypass -h Quest Q00001_LettersOfLove">квест</a></body></html>
            """;
        var english = NpcHtmlCatalog.FromDocuments(new Dictionary<string, string> { ["merchant/30001.htm"] = en });
        var catalog = LocalizationCatalog.FromTables(
            new ListLocalizationLog(),
            ("ru", new Dictionary<string, string> { ["html/merchant/30001.htm"] = ru }));
        var pages = new LocalizedHtml(catalog, english);

        string hit = pages.ReadNpc("ru", "Merchant", 30001, 0);
        Assert.Equal(HtmlL10nMarkup.BypassActions(en), HtmlL10nMarkup.BypassActions(hit));
        Assert.Equal(HtmlL10nMarkup.PlaceholderTokens(en), HtmlL10nMarkup.PlaceholderTokens(hit));
    }
}
