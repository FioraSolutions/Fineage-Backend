namespace Fineage.Zone.NpcHtml;

/// <summary>
/// Mobius <c>handlers/bypasshandlers/PlayerHelp</c> (pinned e4b90cdf): <c>player_help &lt;page&gt;[#&lt;itemId&gt;]</c>
/// serves <c>data/html/help/&lt;page&gt;</c> with no NPC, and the <c>#itemId</c> suffix (the Mobius
/// <c>NpcHtmlMessage(0, itemId)</c>) says which item window the page belongs to. A page argument containing
/// <c>..</c> is refused. The page path comes from the data — there is no list of known pages.
/// </summary>
public sealed class PlayerHelpBypassHandler : IBypassHandler
{
    readonly LocalizedHtml _pages;

    public PlayerHelpBypassHandler(LocalizedHtml pages)
    {
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
    }

    public IReadOnlyList<string> Commands { get; } = ["player_help"];

    /// <summary>The help book has no NPC: Mobius calls PlayerHelp with a null target.</summary>
    public bool RequiresNpc => false;

    public BypassReply Handle(BypassCall call)
    {
        const string prefix = "player_help ";
        if (!call.Command.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            return BypassReply.Fail("bad_request");

        string argument = call.Command[prefix.Length..].Trim();
        if (argument.Length == 0 || argument.Contains("..", StringComparison.Ordinal))
            return BypassReply.Fail("bad_request");

        // Mobius splits the first whitespace token on '#': the part before it is the page, the integer after it
        // is the item id the NpcHtmlMessage is stamped with. Anything past the first token is not part of the page.
        string pageToken = argument.Split(' ', StringSplitOptions.RemoveEmptyEntries)[0];
        string[] parts = pageToken.Split('#');
        string page = parts[0];
        if (page.Length == 0)
            return BypassReply.Fail("bad_request");

        int itemId = 0;
        if (parts.Length > 1 && int.TryParse(parts[1], out int parsed) && parsed > 0)
            itemId = parsed;

        string relative = "help/" + page;
        string? html = _pages.File(call.Language, relative);
        if (html == null)
        {
            ZoneLog.Error($"[player-help] help page missing data/html/{relative} (bypass '{call.Command}')");
            return BypassReply.Page("<html><body>My Text is missing:<br>data/html/" + relative + "</body></html>", itemId);
        }

        return BypassReply.Page(html, itemId);
    }
}
