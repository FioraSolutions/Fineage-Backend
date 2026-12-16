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
        if (string.IsNullOrWhiteSpace(zoneId))
            throw new ArgumentException("zone id is required", nameof(zoneId));
        _zoneId = zoneId.Trim();
    }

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
        out ConsumedZoneTicket? consumed) =>
        _store.TryConsumeZoneTicket(token, account, _zoneId, now, out consumed);
}