using Fineage.Game.Punishment;

namespace Fineage.Accounts;

/// <summary>
/// Issues and consumes Login→Zone opaque tickets backed by <see cref="IAccountStore"/> (Postgres or in-memory).
/// </summary>
public interface IHandoffStore
{
    HandoffTicket Issue(CharacterRecord character, DateTimeOffset now);

    ZoneTicketConsumeStatus TryConsume(
        string token,
        string account,
        DateTimeOffset now,
        out ConsumedZoneTicket? consumed);
}

public sealed class ZoneTicketStore : IHandoffStore
{
    readonly IAccountStore _store;
    readonly string _zoneId;

    public ZoneTicketStore(IAccountStore store, string zoneId)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _zoneId = ZoneTicketIds.Require(zoneId);
    }

    /// <summary>Zone id written into issued tickets and required at consume (must match the world's <c>SessionOwner</c>).</summary>
    public string ZoneId => _zoneId;

    public static ZoneTicketStore ForEnvironment(IAccountStore store) => new(store, ZoneIdentity.Resolve());

    public HandoffTicket Issue(CharacterRecord character, DateTimeOffset now)
    {
        string token = ZoneTickets.IssueToken();
        return _store.IssueZoneTicket(character, token, now, _zoneId);
    }

    public ZoneTicketConsumeStatus TryConsume(
        string token,
        string account,
        DateTimeOffset now,
        out ConsumedZoneTicket? consumed)
    {
        if (!AccountLoginNames.TryNormalizeWire(account, out _))
        {
            consumed = null;
            return ZoneTicketConsumeStatus.Invalid;
        }

        return _store.TryConsumeZoneTicket(token, account, _zoneId, now, out consumed);
    }
}