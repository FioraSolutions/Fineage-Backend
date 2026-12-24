using System.Diagnostics.CodeAnalysis;
using Fineage.Protocol;

namespace Fineage.Zone.Requests;

/// <summary>
/// The line the requestor is shown when the ask runs out: the retail SystemMessage of that refusal, already worded for
/// the target that never replied. <c>null</c> on a kind Mobius clears without a line (<c>RequestPartner.clear</c>,
/// <c>RequestPartner.clear</c>, <c>network/holders/RequestPartner.java:44-50</c>; alliance and command-channel asks) —
/// an explicit silence, not a missing entry.
/// </summary>
internal sealed record RequestExpiryLine(int Id, string Text, string[] Params)
{
    public static RequestExpiryLine Of(int id, string text, params string[] args) => new(id, text, args);
}

/// <summary>
/// An ask one player sends another and waits on. Mobius CT0 Interlude keeps two bookkeepings: <c>RequestPartner</c>
/// (clan <c>RequestJoinPledge.java:71</c> and alliance <c>RequestJoinAlly.java:72</c> go through
/// <c>setRequest</c>, which refuses a busy target with 153 and a still-waiting asker with 164) and
/// <c>Player.onTransactionRequest</c> (<c>entity/actor/Player.java:5852</c>), which records the 15 s deadline on the
/// asker while the target keeps the requestor as its <c>_activeRequester</c>: trade (<c>TradeRequest.java:154</c>),
/// party (<c>RequestJoinParty.java:229, 259</c>), duel (<c>RequestDuelStart.java:137, 160</c>) and command channel
/// (<c>RequestExAskJoinMPCC.java:167</c>). The zone keeps both on the one board below.
/// </summary>
internal enum RequestKind
{
    Trade = 1,
    Party = 2,
    Clan = 3,
    Duel = 4,
    Ally = 5,
    CommandChannel = 6
}

/// <summary>
/// One pending ask: who asked, who must answer, the deadline the asker waits until, and the target's name the expiry
/// line needs. Kind-specific state lives on the subclass, so a caller that needs e.g. a party's item distribution
/// receives a <see cref="PendingPartyInvite"/> rather than testing a kind and casting.
/// </summary>
internal abstract class PendingRequest
{
    protected PendingRequest(int requestorObjectId, int targetObjectId, string targetName, long expiresUnixMs)
    {
        if (requestorObjectId <= 0)
            throw new ArgumentOutOfRangeException(nameof(requestorObjectId), requestorObjectId, "A request needs the object id of its requestor.");
        if (targetObjectId <= 0)
            throw new ArgumentOutOfRangeException(nameof(targetObjectId), targetObjectId, "A request needs the object id of its target.");
        if (expiresUnixMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(expiresUnixMs), expiresUnixMs, "A request needs a deadline.");
        RequestorObjectId = requestorObjectId;
        TargetObjectId = targetObjectId;
        TargetName = targetName ?? throw new ArgumentNullException(nameof(targetName));
        ExpiresUnixMs = expiresUnixMs;
    }

    public int RequestorObjectId { get; }

    public int TargetObjectId { get; }

    /// <summary>The target's name when the ask was recorded: the expiry line names the player who did not reply.</summary>
    public string TargetName { get; }

    /// <summary>Mobius <c>Player._requestExpireTime</c>: <see cref="Protocol.RequestProtocol.TimeoutSeconds"/> after the ask.</summary>
    public long ExpiresUnixMs { get; }

    public abstract RequestKind Kind { get; }

    /// <summary>The line the expiry stage shows the requestor; <c>null</c> for a kind whose decline sends no SystemMessage id (command channel).</summary>
    public abstract RequestExpiryLine? ExpiryLine { get; }

    /// <summary>Mobius <c>Player.isRequestExpired</c>: the asker's 15 s ran out, so a late "yes" is a refusal.</summary>
    public bool Expired(long nowUnixMs) => nowUnixMs >= ExpiresUnixMs;
}

/// <summary>Mobius <c>SendTradeRequest</c> waiting for <c>AnswerTradeRequest</c> (<c>TradeRequest.java:154</c>).</summary>
internal sealed class PendingTrade(int requestorObjectId, int targetObjectId, string targetName, long expiresUnixMs)
    : PendingRequest(requestorObjectId, targetObjectId, targetName, expiresUnixMs)
{
    public override RequestKind Kind => RequestKind.Trade;

    public override RequestExpiryLine ExpiryLine =>
        RequestExpiryLine.Of(RequestProtocol.SysMsgTradeRequestExpired, $"{TargetName} has denied your request to trade.", TargetName);
}

/// <summary>
/// Mobius <c>AskJoinParty</c> waiting for <c>RequestAnswerJoinParty</c>, keeping the inviter's party (0 for a new one)
/// and the distribution the invite carries (<c>Party.setPendingInvitation</c>, <c>entity/groups/Party.java:119-123</c>).
/// </summary>
internal sealed class PendingPartyInvite(
    int requestorObjectId,
    int targetObjectId,
    string targetName,
    long expiresUnixMs,
    int partyId,
    int itemDistribution)
    : PendingRequest(requestorObjectId, targetObjectId, targetName, expiresUnixMs)
{
    /// <summary>The inviter's party at ask time (0 when the inviter has none and would create one on accept).</summary>
    public int PartyId { get; } = partyId;

    public int ItemDistribution { get; } = itemDistribution;

    public override RequestKind Kind => RequestKind.Party;

    /// <summary>
    /// Mobius 135 <c>$s1 did not reply to your invitation; your invite has been canceled.</c> — the line retail shows
    /// when a party invite is left unanswered.
    /// </summary>
    public override RequestExpiryLine ExpiryLine =>
        RequestExpiryLine.Of(RequestProtocol.SysMsgPartyInviteExpired,
            $"{TargetName} did not reply to your invitation; your invite has been canceled.", TargetName);
}

/// <summary>Mobius <c>AskJoinPledge</c> waiting for <c>RequestAnswerJoinPledge</c>.</summary>
internal sealed class PendingClanInvite(
    int requestorObjectId,
    int targetObjectId,
    string targetName,
    long expiresUnixMs,
    int clanId,
    int pledgeType)
    : PendingRequest(requestorObjectId, targetObjectId, targetName, expiresUnixMs)
{
    public int ClanId { get; } = clanId;

    public int PledgeType { get; } = pledgeType;

    public override RequestKind Kind => RequestKind.Clan;

    /// <summary>
    /// Mobius <c>RequestAnswerJoinPledge</c> (answer 0, <c>RequestAnswerJoinPledge.java:62-69</c>) sends 224
    /// <c>$s1 did not respond: Invitation to the clan has been cancelled.</c> to the requestor of an unanswered clan invite.
    /// </summary>
    public override RequestExpiryLine ExpiryLine =>
        RequestExpiryLine.Of(RequestProtocol.SysMsgClanInviteExpired,
            $"{TargetName} did not respond: Invitation to the clan has been cancelled.", TargetName);
}

/// <summary>Mobius <c>ExDuelAskStart</c> waiting for <c>RequestDuelAnswerStart</c>.</summary>
internal sealed class PendingDuelAsk(int requestorObjectId, int targetObjectId, string targetName, long expiresUnixMs, bool party)
    : PendingRequest(requestorObjectId, targetObjectId, targetName, expiresUnixMs)
{
    public bool Party { get; } = party;

    public override RequestKind Kind => RequestKind.Duel;

    /// <summary>
    /// Mobius <c>RequestDuelAnswerStart</c> answers a declined/lapsed challenge with 1931 for 1v1 and 1936 for a party
    /// duel (<c>RequestDuelAnswerStart.java:104-111</c>).
    /// </summary>
    public override RequestExpiryLine ExpiryLine => Party
        ? RequestExpiryLine.Of(RequestProtocol.SysMsgPartyDuelDeclined,
            "The opposing party has declined your challenge to a duel.")
        : RequestExpiryLine.Of(RequestProtocol.SysMsgDuelDeclined,
            $"{TargetName} has declined your challenge to a duel.", TargetName);
}

/// <summary>Mobius <c>AskJoinAlly</c> waiting for <c>RequestAnswerJoinAlly</c>.</summary>
internal sealed class PendingAllyInvite(
    int requestorObjectId,
    int targetObjectId,
    string targetName,
    long expiresUnixMs,
    int allyId)
    : PendingRequest(requestorObjectId, targetObjectId, targetName, expiresUnixMs)
{
    public int AllyId { get; } = allyId;

    public override RequestKind Kind => RequestKind.Ally;

    /// <summary>
    /// Mobius <c>RequestAnswerJoinAlly</c> answer 0 (the client dialog running out) sends the requestor 477
    /// <c>No response. Invitation to join an alliance has been cancelled.</c> (<c>RequestAnswerJoinAlly.java:52-55</c>).
    /// </summary>
    public override RequestExpiryLine ExpiryLine =>
        RequestExpiryLine.Of(RequestProtocol.SysMsgAllyInviteExpired,
            "No response. Invitation to join an alliance has been cancelled.");
}

/// <summary>Mobius <c>ExAskJoinMPCC</c> waiting for <c>RequestExAcceptJoinMPCC</c>.</summary>
internal sealed class PendingCommandChannelAsk(int requestorObjectId, int targetObjectId, string targetName, long expiresUnixMs)
    : PendingRequest(requestorObjectId, targetObjectId, targetName, expiresUnixMs)
{
    public override RequestKind Kind => RequestKind.CommandChannel;

    /// <summary>
    /// Mobius <c>RequestExAcceptJoinMPCC</c> answers "no" with a plain <c>sendMessage</c> text and no SystemMessage id
    /// (<c>RequestExAcceptJoinMPCC.java:67</c>), and the zone's decline path sends none today, so a lapsed ask stays
    /// silent too. That is a gap in the decline path, not a missing entry here.
    /// </summary>
    public override RequestExpiryLine? ExpiryLine => null;
}

/// <summary>
/// The one board of pending asks: Mobius <c>Request._partner</c> on the target and <c>Player._requestExpireTime</c> on
/// the asker, kept here for every kind so one stage expires them all. A player has at most one ask received and one
/// sent at a time — the same slots Mobius keeps — and a duplicate is a missed gate, not a silent overwrite.
/// Entries are walked by target object id, so the expiry stage is deterministic.
/// </summary>
internal sealed class PendingRequestBoard
{
    readonly SortedDictionary<int, PendingRequest> _byTarget = [];
    readonly Dictionary<int, List<PendingRequest>> _byRequestor = [];

    public int Count => _byTarget.Count;

    /// <summary>Mobius <c>Player.isProcessingRequest</c>: an ask received, or an ask this player is still waiting on.</summary>
    public bool Busy(int objectId, long nowUnixMs) => HasReceived(objectId, nowUnixMs) || HasSent(objectId, nowUnixMs);

    public bool HasReceived(int objectId, long nowUnixMs) =>
        _byTarget.TryGetValue(objectId, out var pending) && !pending.Expired(nowUnixMs);

    public bool HasSent(int objectId, long nowUnixMs) =>
        _byRequestor.TryGetValue(objectId, out var sent) && sent.Any(pending => !pending.Expired(nowUnixMs));

    /// <summary>
    /// Records the ask and its deadline. Callers gate on <see cref="Busy"/> first; <see cref="Busy"/> ignores expired
    /// asks, but command handlers run before the request-expiry stage removes them. Expired target entries are
    /// <see cref="Remove"/>d here without re-running expiry notifications (see <c>TickPendingRequestExpiry</c>), so a new
    /// ask matches Mobius <c>getActiveRequester()</c> once the prior deadline passed.
    /// A still-active ask on the target returns false so the loser is refused like Mobius 153.
    /// </summary>
    public bool TryAdd(PendingRequest pending, long nowUnixMs)
    {
        ArgumentNullException.ThrowIfNull(pending);
        if (_byTarget.TryGetValue(pending.TargetObjectId, out var existing))
        {
            if (!existing.Expired(nowUnixMs))
                return false;
            Remove(existing);
        }
        _byTarget[pending.TargetObjectId] = pending;
        if (!_byRequestor.TryGetValue(pending.RequestorObjectId, out var sent))
            _byRequestor[pending.RequestorObjectId] = sent = [];
        sent.Add(pending);
        return true;
    }

    /// <summary>Test-only: records or throws when the target already holds a non-expired ask.</summary>
    internal void Add(PendingRequest pending, long nowUnixMs)
    {
        if (!TryAdd(pending, nowUnixMs))
        {
            _byTarget.TryGetValue(pending.TargetObjectId, out var received);
            throw new InvalidOperationException(
                $"player {pending.TargetObjectId} already has a pending {received?.Kind} request from {received?.RequestorObjectId}; " +
                $"it cannot also receive the {pending.Kind} request from {pending.RequestorObjectId}");
        }
    }

    /// <summary>
    /// The ask <paramref name="targetObjectId"/> received, as <typeparamref name="T"/>; false when there is none or it
    /// is another kind. Expired asks are still returned: the answering packet decides what a late answer means
    /// (Mobius <c>AnswerTradeRequest</c> refuses it, <c>RequestAnswerJoinParty</c> has nothing to answer).
    /// </summary>
    public bool TryReceive<T>(int targetObjectId, [NotNullWhen(true)] out T? pending) where T : PendingRequest
    {
        pending = null;
        if (!_byTarget.TryGetValue(targetObjectId, out var found) || found is not T typed)
            return false;
        pending = typed;
        return true;
    }

    /// <summary>The ask <paramref name="targetObjectId"/> received from <paramref name="requestorObjectId"/>; the answer packet names its requestor.</summary>
    public bool TryTakeReceived<T>(int targetObjectId, int requestorObjectId, [NotNullWhen(true)] out T? pending)
        where T : PendingRequest
    {
        if (!TryReceive<T>(targetObjectId, out var received) || received.RequestorObjectId != requestorObjectId)
        {
            pending = null;
            return false;
        }

        Remove(received);
        pending = received;
        return true;
    }

    /// <summary>The ask <paramref name="targetObjectId"/> received, whoever sent it (duel, alliance, command channel answers carry no requestor id).</summary>
    public bool TryTakeReceived<T>(int targetObjectId, [NotNullWhen(true)] out T? pending) where T : PendingRequest
    {
        if (!TryReceive<T>(targetObjectId, out var received))
        {
            pending = null;
            return false;
        }

        Remove(received);
        pending = received;
        return true;
    }

    public void Remove(PendingRequest pending)
    {
        if (_byTarget.TryGetValue(pending.TargetObjectId, out var live) && ReferenceEquals(live, pending))
            _byTarget.Remove(pending.TargetObjectId);
        if (_byRequestor.TryGetValue(pending.RequestorObjectId, out var sent))
        {
            sent.Remove(pending);
            if (sent.Count == 0)
                _byRequestor.Remove(pending.RequestorObjectId);
        }
    }

    /// <summary>Drops the ask <paramref name="targetObjectId"/> received, whoever sent it.</summary>
    public void DropReceived(int targetObjectId)
    {
        if (_byTarget.TryGetValue(targetObjectId, out var pending))
            Remove(pending);
    }

    /// <summary>Drops every ask the player received or sent: it left the world, so nobody can answer for it.</summary>
    public void Drop(int objectId)
    {
        if (_byTarget.TryGetValue(objectId, out var received))
            Remove(received);
        if (_byRequestor.TryGetValue(objectId, out var sent))
        {
            foreach (var pending in sent.ToList())
                Remove(pending);
        }
    }

    /// <summary>The asks that ran out, in ascending target order, removed from the board: the expiry stage tells each asker.</summary>
    public IReadOnlyList<PendingRequest> TakeExpired(long nowUnixMs)
    {
        if (_byTarget.Count == 0)
            return [];
        List<PendingRequest>? expired = null;
        foreach (var pending in _byTarget.Values)
        {
            if (pending.Expired(nowUnixMs))
                (expired ??= []).Add(pending);
        }

        if (expired == null)
            return [];
        foreach (var pending in expired)
            Remove(pending);
        return expired;
    }

    /// <summary>
    /// Mobius <c>Party.getPendingInvitation() &amp;&amp; !isInvitationRequestExpired()</c>
    /// (<c>RequestJoinParty.java:221</c>): a party waits on one invitation at a time.
    /// </summary>
    public bool PartyWaiting(int partyId, long nowUnixMs)
    {
        if (partyId == 0)
            return false;
        foreach (var pending in _byTarget.Values)
        {
            if (pending is PendingPartyInvite party && party.PartyId == partyId && !pending.Expired(nowUnixMs))
                return true;
        }

        return false;
    }

    /// <summary>The alliance invites into <paramref name="allyId"/> (dissolving the alliance cancels them).</summary>
    public IReadOnlyList<PendingAllyInvite> AllyInvitesOf(int allyId)
    {
        List<PendingAllyInvite>? invites = null;
        foreach (var pending in _byTarget.Values)
        {
            if (pending is PendingAllyInvite ally && ally.AllyId == allyId)
                (invites ??= []).Add(ally);
        }

        return invites ?? [];
    }

    /// <summary>The clan invites into <paramref name="clanId"/> (disbanding the clan cancels them).</summary>
    public IReadOnlyList<PendingClanInvite> ClanInvitesOf(int clanId)
    {
        List<PendingClanInvite>? invites = null;
        foreach (var pending in _byTarget.Values)
        {
            if (pending is PendingClanInvite invite && invite.ClanId == clanId)
                (invites ??= []).Add(invite);
        }

        return invites ?? [];
    }

    /// <summary>Every pending ask, ascending target order; test and operator view.</summary>
    public IReadOnlyList<PendingRequest> Snapshot() => [.. _byTarget.Values];
}
