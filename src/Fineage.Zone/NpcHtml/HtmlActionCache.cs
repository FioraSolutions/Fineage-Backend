namespace Fineage.Zone.NpcHtml;

/// <summary>
/// Mobius <c>HtmlActionScope</c> (pinned e4b90cdf, HtmlActionScope.java:23-29). Each scope keeps its own
/// action list and origin object id: a fresh page replaces only its scope (AbstractHtmlPacket.run clears
/// the scope, then Util.buildHtmlActionCache fills it).
/// </summary>
public enum HtmlActionScope
{
    NpcHtml,
    NpcItemHtml,
    NpcQuestHtml,
    TutorialHtml,
    CommBoardHtml,
}

/// <summary>
/// Port of Mobius <c>Util.buildHtmlBypassCache</c>/<c>buildHtmlLinkCache</c> (Util.java:468-540), extended for
/// Fineage quest datapack links: every <c>action="…"</c> the Interlude client can click (bypass, link, or bare
/// <c>quest_talk:</c> / <c>quest_event:</c> from generated and imported quest HTML). Bypass targets strip an
/// optional <c>-h</c> and truncate at the first <c>$</c> (AbstractHtmlPacket.VAR_PARAM_START_CHAR) so validation
/// accepts client-filled prefixes (Player.java:10493-10510).
/// </summary>
public static class HtmlActionExtractor
{
    const string ActionNeedle = "action=\"";

    public static List<string> Extract(string? html)
    {
        var actions = new List<string>();
        if (string.IsNullOrEmpty(html))
            return actions;

        string lower = html.ToLowerInvariant();
        int searchFrom = 0;
        while (true)
        {
            int start = lower.IndexOf(ActionNeedle, searchFrom, StringComparison.Ordinal);
            if (start < 0)
                break;

            int valueStart = start + ActionNeedle.Length;
            int end = html.IndexOf('"', valueStart);
            if (end < 0)
                break;

            string value = html[valueStart..end].Trim();
            searchFrom = end + 1;
            if (value.Length == 0)
                continue;

            string? cached = CacheableAction(value);
            if (cached != null)
                actions.Add(cached);
        }

        return actions;
    }

    /// <summary>Null when the action must not be cached (empty traversing link).</summary>
    static string? CacheableAction(string value)
    {
        if (Starts(value, "bypass "))
        {
            string bypass = value["bypass ".Length..].Trim();
            if (Starts(bypass, "-h "))
                bypass = bypass[3..].Trim();
            int dollar = bypass.IndexOf('$');
            if (dollar != -1)
                bypass = bypass[..(dollar + 1)];
            return bypass;
        }

        if (Starts(value, "link "))
        {
            string path = value["link ".Length..].Trim();
            // Mobius skips empty / traversing links; the cache keeps the "link " literal.
            if (path.Length == 0 || path.Contains("..", StringComparison.Ordinal))
                return null;
            return "link " + path;
        }

        // Quest list / dialog, tutorial TE* events, etc. — sent as-is in RequestBypassToServer.
        return value;
    }

    static bool Starts(string text, string prefix) =>
        text.Length >= prefix.Length &&
        text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// Port of Mobius <c>Player._htmlActionCaches</c>/<c>_htmlActionOriginObjectIds</c> and
/// <c>validateHtmlAction</c> (Player.java:707,716,10470-10490,10521): per-scope action lists plus the
/// origin object id each scope was last sent with (0 = no NPC). Lives on <see cref="ZoneSession"/>.
/// </summary>
public sealed class HtmlActionCache
{
    readonly List<string>[] _caches = CreateCaches();
    readonly int[] _origins = new int[Enum.GetValues<HtmlActionScope>().Length];

    static List<string>[] CreateCaches()
    {
        var caches = new List<string>[Enum.GetValues<HtmlActionScope>().Length];
        for (int i = 0; i < caches.Length; i++)
            caches[i] = [];
        return caches;
    }

    /// <summary>Mobius <c>clearHtmlActions(scope)</c> (Player.java:10475).</summary>
    public void Clear(HtmlActionScope scope) => _caches[(int)scope].Clear();

    /// <summary>Mobius <c>setHtmlActionOriginObjectId(scope, npcObjId)</c> (Player.java:10485).</summary>
    public void SetOrigin(HtmlActionScope scope, int npcObjId)
    {
        if (npcObjId < 0)
            throw new ArgumentOutOfRangeException(nameof(npcObjId));
        _origins[(int)scope] = npcObjId;
    }

    /// <summary>Mobius <c>addHtmlAction(scope, action)</c> (Player.java:10470).</summary>
    public void Add(HtmlActionScope scope, string action) => _caches[(int)scope].Add(action);

    /// <summary>
    /// Mobius <c>Util.buildHtmlActionCache(player, scope, npcObjId, html)</c> (Util.java:547-561):
    /// stamp the origin, then cache every bypass/link target the page carries.
    /// </summary>
    public void RecordPage(HtmlActionScope scope, int npcObjId, string? html)
    {
        SetOrigin(scope, npcObjId);
        foreach (string action in HtmlActionExtractor.Extract(html))
        {
            string canonical = HtmlActionCommands.Canonicalize(action);
            if (canonical.Length > 0)
                Add(scope, canonical);
        }
    }

    /// <summary>
    /// Mobius <c>Player.validateHtmlAction(action)</c> (Player.java:10521): -1 when the command was never
    /// shown, otherwise the origin object id the matching scope was sent with (0 = NPC-less page).
    /// A cached action ending in <c>$</c> matches any command starting with its prefix.
    /// </summary>
    public int Validate(string action)
    {
        for (int i = 0; i < _caches.Length; i++)
        {
            foreach (string cached in _caches[i])
            {
                if (cached.Length > 0 && cached[^1] == '$')
                {
                    if (action.StartsWith(cached[..^1].Trim(), StringComparison.Ordinal))
                        return _origins[i];
                }
                else if (string.Equals(cached, action, StringComparison.Ordinal))
                {
                    return _origins[i];
                }
            }
        }

        return -1;
    }

    public void ClearAll()
    {
        foreach (var cache in _caches)
            cache.Clear();
        Array.Clear(_origins);
    }
}
