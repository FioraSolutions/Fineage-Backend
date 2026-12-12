namespace Fineage.Zone.NpcHtml;

/// <summary>
/// Substitutes the tokens Mobius writes into an NPC HTML window before send.
/// Mobius fills them in the chat-window sender, not in the page builder: <c>Npc.showChatWindow</c> replaces
/// <c>%npcname%</c> (<c>Npc.java:1036</c>), <c>%objectId%</c> (<c>Npc.java:1037</c>), and <c>%festivalMins%</c>
/// (<c>Npc.java:1038</c>); <c>Npc.insertObjectIdAndShowChatWindow</c> replaces <c>%objectId%</c> (<c>Npc.java:709</c>);
/// <c>DimensionalRiftManager.showHtmlFile</c> replaces <c>%npc_name%</c> (<c>DimensionalRiftManager.java:434</c>);
/// <c>FestivalGuide.showChatWindow</c> replaces its own table tokens (<c>FestivalGuide.java:205-228</c>).
/// Both spellings of the NPC name carry the same value.
/// <para>
/// This is the only place a sender token is expanded. A page builder returns the template with its own table tokens
/// (<c>%count%</c>, <c>%statsTable%</c>, …) filled in, and <c>SendHtml</c> runs the whole page through here.
/// </para>
/// Replacement is literal, not a regular expression. A token with no value behind it stays in the page, so
/// <see cref="Validate"/> can name it — it is never silently blanked.
/// </summary>
public static class NpcHtmlText
{
    public const string ObjectIdToken = "%objectId%";
    public const string NpcIdToken = "%npcId%";
    public const string NpcNameToken = "%npcname%";
    public const string NpcNameUnderscoreToken = "%npc_name%";
    public const string PlayerNameToken = "%playername%";
    public const string PlayerNameUnderscoreToken = "%player_name%";
    public const string FestivalMinsToken = "%festivalMins%";

    /// <summary>
    /// Every token this class owns. A page that still carries one after <see cref="Apply"/> asks for something the
    /// sender did not have; the caller reports it instead of shipping it to the client.
    /// </summary>
    public static readonly IReadOnlyList<string> OwnedTokens =
    [
        ObjectIdToken, NpcIdToken, NpcNameToken, NpcNameUnderscoreToken,
        PlayerNameToken, PlayerNameUnderscoreToken, FestivalMinsToken
    ];

    public const string NothingToSay = "<html><body>I have nothing to say to you.</body></html>";

    /// <summary>
    /// The values of one NPC page. <paramref name="FestivalMins"/> is the seven-signs line Mobius computes in the
    /// sender; a page that needs it and has no line is reported, not handed a zero. <paramref name="Source"/> is the
    /// page key the template came from, so the error names the file — <c>null</c> for html built inline.
    /// </summary>
    public readonly record struct Tokens(
        int ObjectId,
        int NpcId,
        string NpcName,
        string PlayerName,
        string? FestivalMins = null,
        string? Source = null);

    public static string Apply(string? html, Tokens tokens)
    {
        if (string.IsNullOrEmpty(html))
            return "";

        string applied = Replace(html, ObjectIdToken, tokens.ObjectId.ToString());
        applied = Replace(applied, NpcIdToken, tokens.NpcId.ToString());
        applied = Replace(applied, FestivalMinsToken, tokens.FestivalMins);
        applied = Replace(applied, NpcNameToken, tokens.NpcName);
        applied = Replace(applied, NpcNameUnderscoreToken, tokens.NpcName);
        applied = Replace(applied, PlayerNameToken, tokens.PlayerName);
        return Replace(applied, PlayerNameUnderscoreToken, tokens.PlayerName);
    }

    /// <summary>
    /// One line per token still in the page after the sender ran. Two cases: a token of <see cref="OwnedTokens"/>
    /// whose value was missing (an empty NPC name is the usual one), and a <c>%npc…%</c> token outside that set —
    /// the page asks for a token no sender fills, so it has to be taught to <see cref="Apply"/> rather than expanded
    /// by a page builder. Each line carries the NPC object id, the NPC id, and the page file.
    /// </summary>
    public static IReadOnlyList<string> Validate(string? html, Tokens tokens)
    {
        if (string.IsNullOrEmpty(html))
            return [];

        var problems = new List<string>();
        foreach (string token in OwnedTokens)
        {
            if (!html.Contains(token, StringComparison.Ordinal))
                continue;
            string reason = token switch
            {
                NpcNameToken or NpcNameUnderscoreToken => "npc name is empty",
                PlayerNameToken or PlayerNameUnderscoreToken => "player name is empty",
                FestivalMinsToken => "seven signs line is missing",
                _ => "token was not expanded"
            };
            problems.Add(Describe(tokens, token, reason));
        }

        foreach (string token in UnknownNpcTokens(html))
            problems.Add(Describe(tokens, token, "unknown NPC page token: add it to NpcHtmlText.Apply, do not expand it in the page builder"));

        return problems;
    }

    /// <summary>
    /// <c>%npc…%</c> tokens outside <see cref="OwnedTokens"/>. The NPC token family is closed on purpose: a page that
    /// needs a new one has to teach <see cref="Apply"/> about it.
    /// </summary>
    public static IReadOnlyList<string> UnknownNpcTokens(string? html)
    {
        if (string.IsNullOrEmpty(html))
            return [];

        var found = new List<string>();
        int index = 0;
        while (index < html.Length && (index = html.IndexOf('%', index)) >= 0)
        {
            int end = html.IndexOf('%', index + 1);
            if (end < 0)
                break;
            string token = html[index..(end + 1)];
            index = end + 1;
            if (token.Length <= 4 ||
                !token.StartsWith("%npc", StringComparison.OrdinalIgnoreCase) ||
                OwnedTokens.Contains(token, StringComparer.Ordinal) ||
                found.Contains(token, StringComparer.Ordinal))
                continue;
            found.Add(token);
        }

        return found;
    }

    static string Replace(string html, string token, string? value) =>
        string.IsNullOrEmpty(value) ? html : html.Replace(token, value, StringComparison.Ordinal);

    static string Describe(in Tokens tokens, string token, string reason) =>
        "[npc-html] " + token + " in page " + (tokens.Source ?? "(inline)") +
        " for npc objectId=" + tokens.ObjectId + " npcId=" + tokens.NpcId + ": " + reason;
}
