namespace Fineage.Zone.World;

/// <summary>
/// One refusal a gameplay step produced: the code the packet handler returns, the line or page the player was shown,
/// and the subsystem/action that refused. A refusal that is only a counter or only a log line does not exist — every
/// entry here also reached the player, and every player-facing refusal is also logged with its code.
/// </summary>
/// <param name="ObjectId">The character that was refused.</param>
/// <param name="Subsystem">The rule owner, e.g. <c>trainer</c>, <c>village-master</c>, <c>craft</c>, <c>manor</c>.</param>
/// <param name="Action">The command inside that subsystem, e.g. <c>learn</c>, <c>class-change</c>, <c>make-self</c>.</param>
/// <param name="Code">The rejection code the packet handler returns to the ingress.</param>
/// <param name="LineId">The SystemMessage id the player saw, or 0 when the reason was an HTML page.</param>
/// <param name="Line">The text the player saw, or the page name when <paramref name="LineId"/> is 0.</param>
/// <param name="UnixMs">World time of the refusal.</param>
public sealed record ZoneRefusal(
    int ObjectId,
    string Subsystem,
    string Action,
    string Code,
    int LineId,
    string Line,
    long UnixMs);

/// <summary>
/// The one place where a gameplay rule refuses a player. Before this, a refusal was a bare <c>return "bad_request"</c>
/// in the owning subsystem: the client got a generic code, the operator got nothing, and a test could not tell a
/// refusal from a missing success. <see cref="Refuse"/> and <see cref="RefusePage"/> are the only producers: each one
/// tells the player a concrete reason, logs it with the subsystem/action/code, and records it for differential scenes.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>How many refusals the journal keeps for scene assertions. Old entries drop off, newest last.</summary>
    internal const int RefusalHistory = 256;

    readonly Queue<ZoneRefusal> _refusals = new();

    /// <summary>Refusals in the order they happened; used by chain scenes to assert every refusal path.</summary>
    internal IReadOnlyList<ZoneRefusal> RefusalsForTest
    {
        get
        {
            lock (_refusals)
                return [.. _refusals];
        }
    }

    internal void ClearRefusalsForTest()
    {
        lock (_refusals)
            _refusals.Clear();
    }

    /// <summary>
    /// Refuses <paramref name="session"/> with a coded line: the player sees the SystemMessage
    /// (<paramref name="lineId"/> + <paramref name="line"/>), the log carries subsystem/action/code, and the journal
    /// keeps the record. Returns <paramref name="code"/> so the caller writes <c>return Refuse(...)</c>.
    /// </summary>
    string? Refuse(
        ZoneSession session,
        string subsystem,
        string action,
        string code,
        int lineId,
        string line,
        params string[] args)
    {
        NotifyLine(session.ObjectId, lineId, line, args);
        RecordRefusal(session, subsystem, action, code, lineId, line);
        return code;
    }

    /// <summary>
    /// Refuses with an HTML page that is already being sent (a village-master or shop page is the player-facing
    /// reason). The record names the page so the operator and the scene can still tell what refused.
    /// </summary>
    string? RefusePage(
        ZoneSession session,
        string subsystem,
        string action,
        string code,
        string page)
    {
        RecordRefusal(session, subsystem, action, code, 0, page);
        return code;
    }

    /// <summary>Records a refusal whose reason the caller already sent as a page (see <see cref="RefusePage"/>).</summary>
    void RecordRefusal(ZoneSession session, string subsystem, string action, string code, int lineId, string line)
    {
        var record = new ZoneRefusal(session.ObjectId, subsystem, action, code, lineId, line, NowUnixMs());
        lock (_refusals)
        {
            _refusals.Enqueue(record);
            while (_refusals.Count > RefusalHistory)
                _refusals.Dequeue();
        }

        ZoneLog.Refusal(session.WireSessionId, session.Name, subsystem, action, code, lineId, line);
    }
}
