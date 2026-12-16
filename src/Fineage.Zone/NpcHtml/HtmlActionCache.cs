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
/// Port of Mobius <c>Util.buildHtmlBypassCache</c>/<c>buildHtmlLinkCache</c> (Util.java:468-540): extract the
/// action targets an <c>action="bypass -h ..."</c> / <c>action="bypass ..."</c> / <c>action="link ..."</c>
/// attribute carries. A target parameterised with a <c>$var</c> is truncated at the first <c>$</c>
/// (AbstractHtmlPacket.VAR_PARAM_START_CHAR) — the client fills the value in, so validation later accepts
/// any command starting with the cached prefix (Player.java:10493-10510).
/// </summary>
public static class HtmlActionExtractor
{
    public static List<string> Extract(string? html)
    {
        var actions = new List<string>();
        if (string.IsNullOrEmpty(html))
            return actions;

        string lower = html.ToLowerInvariant();
        ExtractKind(html, lower, "=\"bypass ", 9, actions);
        ExtractKind(html, lower, "=\"link ", 7, actions, prefixLink: true);
        return actions;
    }

    static void ExtractKind(string html, string lower, string needle, int skip, List<string> actions, bool prefixLink = false)
    {
        int end = 0;
        int start = lower.IndexOf(needle, end, StringComparison.Ordinal);
        while (start != -1)
        {
            int valueStart = start + skip;
            end = lower.IndexOf('"', valueStart);
            if (end == -1)
                break;

            string value = html[valueStart..end].Trim();
            if (prefixLink)
            {
                // Mobius skips empty / traversing links; the cache keeps the "link " literal.
                if (value.Length == 0 || value.Contains("..", StringComparison.Ordinal))
                {
                    start = lower.IndexOf(needle, end, StringComparison.Ordinal);
                    continue;
                }
                actions.Add("link " + value);
            }
            else
            {
                int hPos = lower.IndexOf("-h ", valueStart, end - valueStart, StringComparison.Ordinal);
                string bypass = hPos != -1 ? html[(hPos + 3)..end].Trim() : value;
                int dollar = bypass.IndexOf('$');
                if (dollar != -1)
                    bypass = bypass[..(dollar + 1)];
                actions.Add(bypass);
            }

            start = lower.IndexOf(needle, end, StringComparison.Ordinal);
        }
    }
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
            Add(scope, action);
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
                else if (MatchesCachedAction(action, cached))
                {
                    return _origins[i];
                }
            }
        }

        return -1;
    }

    /// <summary>
    /// Mobius compares the bypass string the client sends with what was cached from the page. Datapack links
    /// often render as <c>npc_&lt;objectId&gt;_Chat 1</c> while the wire may carry <c>Chat 1</c> with
    /// <see cref="Fineage.Protocol.BypassRequestMsg.NpcObjectId"/> set — same click, one mechanism.
    /// </summary>
    static bool MatchesCachedAction(string action, string cached)
    {
        if (string.Equals(cached, action, StringComparison.Ordinal))
            return true;

        if (TryParseNpcScopedBypass(cached, out _, out string cachedTail) &&
            string.Equals(action, cachedTail, StringComparison.Ordinal))
            return true;

        if (!TryParseNpcScopedBypass(action, out int actionNpc, out string actionTail))
            return false;

        if (string.Equals(cached, actionTail, StringComparison.Ordinal))
            return true;

        return TryParseNpcScopedBypass(cached, out int cachedNpc, out string cachedTail2) &&
               actionNpc == cachedNpc &&
               string.Equals(cachedTail2, actionTail, StringComparison.Ordinal);
    }

    static bool TryParseNpcScopedBypass(string text, out int npcObjectId, out string tail)
    {
        npcObjectId = 0;
        tail = "";
        if (!text.StartsWith("npc_", StringComparison.OrdinalIgnoreCase))
            return false;
        int split = text.IndexOf('_', 4);
        if (split <= 4 || !int.TryParse(text.AsSpan(4, split - 4), out npcObjectId) || npcObjectId <= 0)
            return false;
        tail = text[(split + 1)..].Trim();
        return tail.Length > 0;
    }

    public void ClearAll()
    {
        foreach (var cache in _caches)
            cache.Clear();
        Array.Clear(_origins);
    }
}
