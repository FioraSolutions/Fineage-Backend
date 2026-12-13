using Fineage.Zone.NpcHtml;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1238: the help book (item 5588) is shown with <c>NpcObjectId = 0</c>, so its
/// <c>bypass -h player_help tutorial/5588-1.htm#5588</c> links arrive with no NPC. Mobius validates the action
/// against the last HTML origin (<c>Player.validateHtmlAction</c> returns 0 for NPC-less HTML) and calls the
/// handler with a null target (<c>RequestBypassToServer</c>); <c>PlayerHelp</c> then serves
/// <c>data/html/help/&lt;page&gt;</c>. A bypass that does need an NPC must still be refused with npc 0.
/// </summary>
[Trait("Category", "Integration")]
public sealed class PlayerHelpBypassTests
{
    static NpcHtmlCatalog HelpCatalog() =>
        NpcHtmlCatalog.FromDocuments(new Dictionary<string, string>
        {
            ["help/5588.htm"] = "<html><body>Book index</body></html>",
            ["help/tutorial/5588-1.htm"] = "<html><body>Chapter one</body></html>",
        });

    [Fact]
    public async Task Player_help_without_npc_serves_the_help_page()
    {
        using var bench = new WorldBench(html: HelpCatalog());
        var player = await bench.EnterAsync("helper", "HelpReader");

        string? error = await bench.World.TryBypassAsync(
            player.Session, npcObjectId: 0, "bypass -h player_help tutorial/5588-1.htm#5588", CancellationToken.None);

        Assert.Null(error);
        var page = bench.Rec.LastHtml();
        Assert.NotNull(page);
        Assert.Equal(0, page!.NpcObjectId);
        Assert.Equal(5588, page.ItemId);
        Assert.Contains("Chapter one", page.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Player_help_without_npc_names_the_missing_page()
    {
        using var bench = new WorldBench(html: HelpCatalog());
        var player = await bench.EnterAsync("helper2", "LostReader");

        string? error = await bench.World.TryBypassAsync(
            player.Session, npcObjectId: 0, "bypass -h player_help tutorial/9999-9.htm#5588", CancellationToken.None);

        Assert.Null(error);
        var page = bench.Rec.LastHtml();
        Assert.NotNull(page);
        Assert.Contains("data/html/help/tutorial/9999-9.htm", page!.Html, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Npc_bound_bypass_without_npc_is_still_refused()
    {
        using var bench = new WorldBench(html: HelpCatalog());
        var player = await bench.EnterAsync("helper3", "ChatReader");

        // Chat needs an NPC: with npc 0 the split itself refuses, exactly as before the no-NPC branch existed.
        string? error = await bench.World.TryBypassAsync(
            player.Session, npcObjectId: 0, "Chat 1", CancellationToken.None);

        Assert.Equal("bad_request", error);
        Assert.DoesNotContain(bench.Rec.Html(), h => h.Html.Contains("Chapter one", StringComparison.Ordinal));
    }

    /// <summary>
    /// Round 2 (#1238): "needs no NPC" is the handler's own declaration, asked through the registry — the parser
    /// knows no command names. A registered handler that requires an NPC must stay unreachable with npc 0 even
    /// when the command parses cleanly as a no-NPC candidate.
    /// </summary>
    [Fact]
    public async Task Registered_npc_bound_handler_is_not_reached_without_npc()
    {
        var registry = BypassRegistry.CreateDefault(HelpCatalog());
        registry.Register(new NpcBoundProbeHandler());
        using var bench = new WorldBench(html: HelpCatalog(), bypasses: registry);
        var player = await bench.EnterAsync("probe", "ProbeReader");

        string? error = await bench.World.TryBypassAsync(
            player.Session, npcObjectId: 0, "probe_only hello", CancellationToken.None);

        Assert.Equal("bad_request", error);
        Assert.DoesNotContain(bench.Rec.Html(), h => h.Html.Contains("PROBE", StringComparison.Ordinal));
    }

    /// <summary>
    /// The candidate parser stays pure: normalization and safety refusals only. Any token with an argument
    /// parses — the registry's RequiresNpc decision is what gates dispatch, not this parser.
    /// </summary>
    [Fact]
    public void No_npc_candidate_parser_is_pure_and_refuses_unsafe_shapes()
    {
        Assert.True(BypassCommands.TrySplitNpcLess("player_help tutorial/5588-1.htm#5588", out string command));
        Assert.Equal("player_help tutorial/5588-1.htm#5588", command);

        Assert.True(BypassCommands.TrySplitNpcLess("bypass -h player_help tutorial/5588-1.htm#5588", out command));
        Assert.Equal("player_help tutorial/5588-1.htm#5588", command);

        // Unknown tokens parse too; FindNpcLess is the gate, and the NPC-bound TrySplit still refuses npc 0.
        Assert.True(BypassCommands.TrySplitNpcLess("Chat 1", out command));
        Assert.Equal("Chat 1", command);
        Assert.False(BypassCommands.TrySplit(0, "Chat 1", out _, out _));

        // Bare token, npc_<id>_ form, traversal, and control chars never parse as a no-NPC candidate.
        Assert.False(BypassCommands.TrySplitNpcLess("player_help", out _));
        Assert.False(BypassCommands.TrySplitNpcLess("npc_61000_Chat 1", out _));
        Assert.False(BypassCommands.TrySplitNpcLess("player_help ../secret.htm#1", out _));
        Assert.False(BypassCommands.TrySplitNpcLess("player_help a.htm\n#1", out _));
    }

    /// <summary>A handler that needs its NPC: the default RequiresNpc (true) must keep it off the npc-0 branch.</summary>
    sealed class NpcBoundProbeHandler : IBypassHandler
    {
        public IReadOnlyList<string> Commands { get; } = ["probe_only"];

        public BypassReply Handle(BypassCall call) => BypassReply.Page("<html><body>PROBE</body></html>");
    }
}
