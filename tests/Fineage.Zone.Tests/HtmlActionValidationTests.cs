using Fineage.Protocol;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Spawns;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Mobius Player.validateHtmlAction (Player.java:10521, RequestBypassToServer.java:93-115):
/// a bypass is only dispatched when the command was actually shown in the last HTML sent to that
/// player; otherwise it is dropped. Issue #1271.
/// </summary>
public sealed class HtmlActionValidationTests
{
    const int MerchantObjectId = 61000;
    const int MerchantNpcId = 30001;

    [Fact]
    public async Task Unshown_bypass_is_dropped_without_any_html()
    {
        var bench = Open();
        BenchPlayer actor = await bench.EnterAsync("sneak", "Sneak");

        // No Talk, no page: nothing was ever shown to this player. On dev this command is dispatched.
        Assert.Equal("html_action", await actor.BypassAsync(MerchantObjectId, "Chat 1"));
        Assert.Empty(Bench(bench, FanoutHtml));
    }

    [Fact]
    public void Datapack_npc_prefix_is_canonicalized_in_the_cache()
    {
        var cache = new HtmlActionCache();
        const int gateObjectId = 50_010;
        string html =
            "<html><body><a action=\"bypass -h npc_50010_Chat 1\">Teleport</a></body></html>";
        cache.RecordPage(HtmlActionScope.NpcHtml, gateObjectId, html);

        Assert.Equal(gateObjectId, cache.Validate("Chat 1"));
        Assert.Equal(-1, cache.Validate("npc_50010_Chat 1"));
        Assert.Equal(-1, cache.Validate("Chat 2"));
    }

    [Fact]
    public async Task Roxxy_smoke_talk_then_chat1_bypass_passes_html_action()
    {
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        BenchPlayer actor = await bench.EnterAsync("traveller", "Traveller");
        var roxxy = TalkingIsland.Villagers[0];
        actor.MoveTo(roxxy.X, roxxy.Y, roxxy.Z);

        Assert.Null(await actor.Talk(roxxy.ObjectId));
        Assert.Contains("Chat 1", LastHtml(bench), StringComparison.Ordinal);
        Assert.Null(await actor.BypassAsync(roxxy.ObjectId, "Chat 1"));
    }

    [Fact]
    public async Task Html_action_cache_is_filled_when_npc_html_cannot_fanout()
    {
        var bench = Open();
        BenchPlayer actor = await bench.EnterAsync("gate", "Gate");
        bench.World.NetBridge = null;

        Assert.Null(await actor.Talk(MerchantObjectId));
        Assert.Equal(MerchantObjectId, actor.Session.HtmlActions.Validate("Chat 1"));
        Assert.Empty(Bench(bench, FanoutHtml));
    }

    [Fact]
    public void Bare_quest_talk_action_is_cached_and_validates()
    {
        var cache = new HtmlActionCache();
        const int nakusinObjectId = 61_147;
        string html =
            "<html><body><a action=\"quest_talk:4\">Long Live the Pa'agrio Lord</a></body></html>";
        cache.RecordPage(HtmlActionScope.NpcHtml, nakusinObjectId, html);

        Assert.Equal(nakusinObjectId, cache.Validate("quest_talk:4"));
        Assert.Equal(-1, cache.Validate("quest_talk:5"));
    }

    [Fact]
    public void Bare_quest_event_action_is_cached_and_validates()
    {
        var cache = new HtmlActionCache();
        string html = "<html><body><a action=\"quest_event:4:30578-03\">Say yes.</a></body></html>";
        cache.RecordPage(HtmlActionScope.NpcHtml, 30578, html);

        Assert.Equal(30578, cache.Validate("quest_event:4:30578-03"));
    }

    [Fact]
    public async Task Shown_bypass_passes_and_stale_link_is_dropped_after_a_newer_page()
    {
        var bench = Open();
        BenchPlayer actor = await bench.EnterAsync("talker", "Talker");

        Assert.Null(await actor.Talk(MerchantObjectId));
        // The merchant first page links to page one (Chat 1) — shown, so it passes.
        Assert.Null(await actor.BypassAsync(MerchantObjectId, "Chat 1"));
        Assert.Contains("page-one", LastHtml(bench), StringComparison.Ordinal);

        // The page-one body carries no link back: the NPC_HTML scope was cleared on send, so the
        // original page's links are stale and must no longer dispatch (Mobius AbstractHtmlPacket.run).
        Assert.Equal("html_action", await actor.BypassAsync(MerchantObjectId, "Chat 1"));
    }

    static WorldBench Open()
    {
        var catalog = NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["merchant/30001.htm"] =
                "<html><body>Lector <a action=\"bypass -h Chat 1\">next</a></body></html>",
            ["merchant/30001-1.htm"] = "<html><body>page-one</body></html>",
        });
        return new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: MerchantAt(Spawns.HumanStartX, Spawns.HumanStartY, Spawns.HumanStartZ),
            html: catalog,
            bypasses: BypassRegistry.CreateDefault(catalog)
);
    }

    static List<object?[]> Bench(WorldBench bench, string method) => bench.Rec.Of(method);

    static string LastHtml(WorldBench bench) =>
        Assert.IsType<NpcHtmlMsg>(Bench(bench, FanoutHtml).Last()[1]).Html;

    const string FanoutHtml = "FanoutNpcHtml";

    static SpawnCatalog MerchantAt(int x, int y, int z)
    {
        var npc = new SpawnNpcDefinition(
            MerchantObjectId, MerchantNpcId, "Lector", x, y, z, 0, false, 100, 80f, 40f, 60, 0, "Trader", "Merchant");
        var map = new SpawnMapDefinition(SpawnCatalog.DefaultMapId, true, [npc]);
        return SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [SpawnCatalog.DefaultMapId] = map });
    }
}
