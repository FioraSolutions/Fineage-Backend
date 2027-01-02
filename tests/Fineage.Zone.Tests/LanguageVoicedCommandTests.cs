using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Game.L10n;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class LanguageVoicedCommandTests
{
    static SystemMessageMsg LastSys(WorldBench kit) =>
        Assert.IsType<SystemMessageMsg>(kit.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Last()[1]);

    [Fact]
    public async Task Default_account_language_is_English()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        Assert.Equal(PlayerLocale.Default, me.Session.Language);
    }

    [Fact]
    public async Task Lang_ru_switches_session_and_persists_on_account()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("languser", "h", "s", 1, null));
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: store);
        var me = await kit.EnterAsync(account: "languser");

        Assert.Null(await kit.World.TrySayAsync(me.Session, ".lang ru", ChatProtocol.All, DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.Equal("ru", me.Session.Language);
        Assert.Equal("ru", store.GetLanguage("languser"));

        var line = LastSys(kit);
        Assert.Equal("Язык интерфейса сервера: ru.", line.Text);
    }

    [Fact]
    public async Task Lang_en_restores_English_after_Russian()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("backen", "h", "s", 1, null));
        Assert.True(store.TrySetLanguage("backen", "ru"));
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, store: store);
        var me = await kit.EnterAsync(account: "backen");
        kit.World.ApplyPlayerLanguage(me.Session, sent: null);
        Assert.Equal("ru", me.Session.Language);

        Assert.Null(await kit.World.TrySayAsync(me.Session, ".lang en", ChatProtocol.All, DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.Equal("en", me.Session.Language);
        Assert.Equal("en", store.GetLanguage("backen"));
        Assert.Equal("Player language set to en.", LastSys(kit).Text);
    }

    [Fact]
    public async Task Lang_without_argument_shows_usage()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();

        Assert.Null(await kit.World.TrySayAsync(me.Session, ".lang", ChatProtocol.All, DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.Equal("Usage: .lang en | .lang ru", LastSys(kit).Text);
    }

    [Fact]
    public async Task Russian_session_serves_localized_Roien_dialog_after_lang_ru()
    {
        var log = new ListLocalizationLog();
        string dataRoot = DataRoot();
        var l10n = LocalizationCatalog.Load(dataRoot, log);
        Assert.True(l10n.TryExact("ru", "html/default/30008.htm", out string shippedRu));

        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, html: NpcHtmlCatalog.LoadDefault());
        var me = await kit.EnterAsync();

        Assert.Null(await kit.World.TrySayAsync(me.Session, ".lang ru", ChatProtocol.All, DateTimeOffset.UtcNow, CancellationToken.None));
        string roienRu = kit.World.ReadNpcPage(me.Session.Language, "Folk", 30008, 0);
        Assert.Equal(shippedRu, roienRu);
        Assert.Equal(HtmlL10nMarkup.BypassActions(shippedRu), HtmlL10nMarkup.BypassActions(
            kit.World.ReadNpcPage("en", "Folk", 30008, 0)));
        Assert.Contains("Роен", roienRu, StringComparison.OrdinalIgnoreCase);
    }

    static string DataRoot()
    {
        string? mapFile = TeleportCatalog.FindFile(MapRegionCatalog.FileName)
            ?? throw new InvalidOperationException("map-regions.json not found");
        return Path.GetDirectoryName(mapFile)
            ?? throw new InvalidOperationException("map-regions.json has no directory");
    }
}