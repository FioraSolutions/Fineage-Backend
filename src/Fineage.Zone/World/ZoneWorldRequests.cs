using System.Diagnostics.CodeAnalysis;
using Fineage.Protocol;
using Fineage.Zone.Requests;

namespace Fineage.Zone.World;

/// <summary>
/// Asks between two players, after Mobius <c>Request</c> / <c>Player.onTransactionRequest</c> /
/// <c>isProcessingRequest</c> / <c>isRequestExpired</c>: one board, one 15 s clock
/// (<see cref="RequestProtocol.TimeoutSeconds"/>), one stage that expires them and tells the asker with the line of
/// that ask kind. Trade, party, clan, duel, alliance and command channel asks all live here; before this each kept its
/// own dictionary, deadline field and cleanup call, and party had none at all.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// Mobius 153: the target still waits on an unanswered ask, so the new ask is refused
    /// (<c>RequestPartner.setRequest</c>, <c>RequestJoinParty.java:164-171</c>, <c>RequestDuelStart.java:149, 172</c>).
    /// </summary>
    public const int SysMsgTargetBusy = RequestProtocol.SysMsgTargetBusy;

    /// <summary>Mobius 164: the asker itself is still waiting on its previous ask (<c>RequestPartner.java:109-113</c>).</summary>
    public const int SysMsgWaitingForReply = RequestProtocol.SysMsgWaitingForReply;

    /// <summary>Mobius 119, kept under its old name for the trade tests and readers.</summary>
    public const int SysMsgTradeRequestExpired = RequestProtocol.SysMsgTradeRequestExpired;

    /// <summary>Mobius 135: a party invite nobody answered.</summary>
    public const int SysMsgPartyInviteExpired = RequestProtocol.SysMsgPartyInviteExpired;

    /// <summary>Mobius 224: a clan invite nobody answered.</summary>
    public const int SysMsgClanInviteExpired = RequestProtocol.SysMsgClanInviteExpired;

    readonly PendingRequestBoard _requests = new();

    /// <summary>The one board of pending asks (trade, party, clan, duel, alliance, command channel).</summary>
    internal PendingRequestBoard Board => _requests;

    /// <summary>Mobius <c>Player.isProcessingRequest</c>: an ask received, or an ask this player still waits on.</summary>
    bool IsProcessingRequest(int objectId, long now) => _requests.Busy(objectId, now);

    /// <summary>Deadline of a new ask: Mobius <c>_requestExpireTime</c> (<c>Player.onTransactionRequest</c>).</summary>
    static long RequestDeadline(long now) => now + RequestProtocol.TimeoutMs;

    /// <summary>
    /// Mobius <c>RequestPartner.setRequest</c> / <c>RequestJoinParty</c> gate on the asker: it still waits on an ask, so
    /// it gets 164 and nothing is recorded. True when the ask must stop here.
    /// </summary>
    bool RefuseWhileWaiting(ZoneSession asker, long now)
    {
        if (!IsProcessingRequest(asker.ObjectId, now))
            return false;
        SelfLine(asker, SysMsgWaitingForReply, "Waiting for another reply.");
        return true;
    }

    /// <summary>
    /// Mobius <c>RequestPartner.setRequest</c> / <c>RequestJoinParty</c> gate on the target: it still holds an ask, so
    /// the asker gets 153 naming it and nothing is recorded. True when the ask must stop here.
    /// </summary>
    bool RefuseBusyTarget(ZoneSession asker, ZoneEntity target, long now)
    {
        if (!IsProcessingRequest(target.ObjectId, now))
            return false;
        SelfLine(asker, SysMsgTargetBusy, $"{target.Name} is busy. Please try again later.", target.Name);
        return true;
    }

    /// <summary>Records the ask once its target and its asker passed the <see cref="IsProcessingRequest"/> gates.</summary>
    bool TryAddPendingRequest(PendingRequest pending, long nowUnixMs) => _requests.TryAdd(pending, nowUnixMs);

    /// <summary>The ask <paramref name="targetObjectId"/> received, of the ask kind <typeparamref name="T"/>.</summary>
    bool TryReceiveRequest<T>(int targetObjectId, [NotNullWhen(true)] out T? pending) where T : PendingRequest =>
        _requests.TryReceive(targetObjectId, out pending);

    /// <summary>Takes the ask <paramref name="targetObjectId"/> received from <paramref name="requestorObjectId"/>.</summary>
    bool TryTakeRequestFrom<T>(int targetObjectId, int requestorObjectId, [NotNullWhen(true)] out T? pending)
        where T : PendingRequest =>
        _requests.TryTakeReceived(targetObjectId, requestorObjectId, out pending);

    /// <summary>Takes the ask <paramref name="targetObjectId"/> received, whoever sent it.</summary>
    bool TryTakeRequest<T>(int targetObjectId, [NotNullWhen(true)] out T? pending) where T : PendingRequest =>
        _requests.TryTakeReceived(targetObjectId, out pending);

    /// <summary>Cancels one ask (the asker withdrew, or the answer took it).</summary>
    void DropPendingRequest(PendingRequest pending) => _requests.Remove(pending);

    /// <summary>Every ask the player received or sent: it left the world.</summary>
    void DropPendingRequestsOf(int objectId) => _requests.Drop(objectId);

    /// <summary>
    /// Mobius <c>Player.isRequestExpired</c> ticked every step: an ask the target never answered is dropped and the
    /// asker is told with the line of that ask kind, so no asker waits forever and no target stays blocked. Mobius
    /// schedules the clear per request (<c>RequestPartner.setOnRequestTimer</c>, <c>RequestPartner.java:124-129</c>); the zone runs
    /// one stage instead, which keeps the whole board on the simulation clock and its order deterministic.
    /// </summary>
    void TickPendingRequestExpiry(long now)
    {
        foreach (var pending in _requests.TakeExpired(now))
        {
            if (pending.ExpiryLine is { } line)
                NotifyLine(pending.RequestorObjectId, line.Id, line.Text, line.Params);
            else
                ZoneLog.Info($"request expired kind={pending.Kind} from={pending.RequestorObjectId} to={pending.TargetObjectId}: no line");
        }
    }

    /// <summary>Test hook: the pending asks on the board, ascending target order.</summary>
    internal IReadOnlyList<PendingRequest> PendingRequests => _requests.Snapshot();
}
