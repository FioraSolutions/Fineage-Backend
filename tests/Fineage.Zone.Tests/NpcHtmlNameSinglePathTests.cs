using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.NpcHtml;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1237: the NPC name reaches a page through exactly one path — <c>NpcHtmlText.Apply</c>, called by <c>SendHtml</c>.
/// Mobius substitutes it in the chat-window sender (<c>Npc.showChatWindow</c>, Npc.java:1036 for <c>%npcname%</c>;
/// <c>DimensionalRiftManager.showHtmlFile</c>, DimensionalRiftManager.java:430-434 for <c>%npc_name%</c>), never in the
/// page builder. The festival and rift builders used to replace the token themselves, so <c>%npc_name%</c> — which
/// <c>Apply</c> did not know — only rendered because of that second path.
/// </summary>
[Trait("Category", "Integration")]
public sealed class NpcHtmlNameSinglePathTests
{
    const int GuideObjectId = 62000;
    const int GuideNpcId = 31127;

    /// <summary>
    /// The rift pages (<c>seven_signs/rift/*.htm</c>) spell the name <c>%npc_name%</c>. Mobius fills it in the sender,
    /// so a rift page that reaches the client through <c>SendHtml</c> must arrive with the name in place.
    /// </summary>
    [Fact]
    public async Task Rift_page_gets_the_npc_name_from_the_sender()
    {
        var catalog = NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["seven_signs/rift/NoParty.htm"] = "<html><body>%npc_name%:<br>You must be in a party.</body></html>",
            ["default/31493.htm"] = "<html><body><a action=\"bypass -h npc_%objectId%_EnterRift 1\">Enter</a></body></html>"
        });
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: NpcAt(94000, 31493, "Rift Post Hero", "Folk"),
            html: catalog,
            bypasses: BypassRegistry.CreateDefault(catalog)
);
        BenchPlayer actor = await bench.EnterAsync("riffer", "Talker");

        // Mobius Rift handler: EnterRift without a party answers NoParty.htm. The link is on the
        // manager's first page, so talk before clicking it (#1271).
        Assert.Null(await actor.Talk(94000));
        Assert.Null(await actor.BypassAsync(0, "npc_94000_EnterRift 1"));

        string html = LastHtml(bench);
        Assert.DoesNotContain("%npc_name%", html, StringComparison.Ordinal);
        Assert.Contains("Rift Post Hero", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// The festival guide's first page is built by <c>LoadFestivalHtml</c> and sent through <c>SendHtml</c>. Both
    /// spellings of the name token must be filled by <c>Apply</c>; the builder must not replace either itself.
    /// </summary>
    [Fact]
    public async Task Festival_page_gets_the_npc_name_from_the_sender()
    {
        var catalog = NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["seven_signs/festival/dawn_guide.htm"] = "<html><body>%npcname% / %npc_name% %festivalMins%</body></html>"
        });
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            spawns: NpcAt(GuideObjectId, GuideNpcId, "Festival Guide", "FestivalGuide"),
            html: catalog,
            bypasses: BypassRegistry.CreateDefault(catalog)
);
        BenchPlayer actor = await bench.EnterAsync("festive", "Talker");

        Assert.Null(await actor.Talk(GuideObjectId));

        string html = LastHtml(bench);
        Assert.DoesNotContain("%npcname%", html, StringComparison.Ordinal);
        Assert.DoesNotContain("%npc_name%", html, StringComparison.Ordinal);
        Assert.Contains("Festival Guide / Festival Guide", html, StringComparison.Ordinal);
    }

    /// <summary>
    /// A token in the NPC family that <c>Apply</c> does not own is not a value to invent: it is reported with the NPC
    /// id and the page file, and the token stays in the page instead of being quietly blanked.
    /// </summary>
    [Fact]
    public void An_unknown_npc_placeholder_is_reported_with_the_npc_id_and_the_file()
    {
        var tokens = new NpcHtmlText.Tokens(
            97071, 31493, "Rift Post Hero", "Talker", Source: "seven_signs/rift/NoParty.htm");

        string html = NpcHtmlText.Apply("<html><body>%npc_name% %npc_rank%</body></html>", tokens);

        Assert.Equal("<html><body>Rift Post Hero %npc_rank%</body></html>", html);
        IReadOnlyList<string> problems = NpcHtmlText.Validate(html, tokens);

        string line = Assert.Single(problems);
        Assert.Contains("%npc_rank%", line, StringComparison.Ordinal);
        Assert.Contains("31493", line, StringComparison.Ordinal);
        Assert.Contains("seven_signs/rift/NoParty.htm", line, StringComparison.Ordinal);
    }

    /// <summary>
    /// A name token with no name behind it (an NPC row whose name never resolved) is an error naming the NPC and the
    /// page, and the token is left visible rather than replaced by an empty string.
    /// </summary>
    [Fact]
    public void A_missing_npc_name_is_reported_and_the_token_stays()
    {
        var tokens = new NpcHtmlText.Tokens(
            97071, 31493, "", "Talker", Source: "seven_signs/festival/dawn_guide.htm");

        string html = NpcHtmlText.Apply("<html><body>%npcname% / %npc_name%</body></html>", tokens);

        Assert.Equal("<html><body>%npcname% / %npc_name%</body></html>", html);
        IReadOnlyList<string> problems = NpcHtmlText.Validate(html, tokens);
        Assert.Equal(2, problems.Count);
        Assert.All(problems, line =>
        {
            Assert.Contains("31493", line, StringComparison.Ordinal);
            Assert.Contains("seven_signs/festival/dawn_guide.htm", line, StringComparison.Ordinal);
        });
    }

    static List<object?[]> Bench(WorldBench bench, string method) => bench.Rec.Of(method);

    static string LastHtml(WorldBench bench) =>
        Assert.IsType<NpcHtmlMsg>(Bench(bench, "FanoutNpcHtml").Last()[1]).Html;

    static SpawnCatalog NpcAt(int objectId, int npcId, string name, string npcType)
    {
        var npc = new SpawnNpcDefinition(
            objectId, npcId, name, Spawns.HumanStartX, Spawns.HumanStartY, Spawns.HumanStartZ,
            0, false, 100, 80f, 40f, 60, 0, "", npcType,
                      Lethalable: true);
        var map = new SpawnMapDefinition(SpawnCatalog.DefaultMapId, true, [npc]);
        return SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { [SpawnCatalog.DefaultMapId] = map });
    }
}
