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

    [Fact]
    public void No_npc_commands_parse_without_an_npc_but_npc_token_does_not()
    {
        Assert.True(BypassCommands.TrySplitNpcLess("player_help tutorial/5588-1.htm#5588", out string command));
        Assert.Equal("player_help tutorial/5588-1.htm#5588", command);

        Assert.True(BypassCommands.TrySplitNpcLess("bypass -h player_help tutorial/5588-1.htm#5588", out command));
        Assert.Equal("player_help tutorial/5588-1.htm#5588", command);

        // Not a no-NPC command: the NPC-bound parser still owns it and refuses it without an id.
        Assert.False(BypassCommands.TrySplitNpcLess("Chat 1", out _));
        Assert.False(BypassCommands.TrySplit(0, "Chat 1", out _, out _));

        // player_help with no page argument, with a traversal, and with control chars never parse.
        Assert.False(BypassCommands.TrySplitNpcLess("player_help", out _));
        Assert.False(BypassCommands.TrySplitNpcLess("player_help ../secret.htm#1", out _));
        Assert.False(BypassCommands.TrySplitNpcLess("player_help a.htm\n#1", out _));
    }
}
