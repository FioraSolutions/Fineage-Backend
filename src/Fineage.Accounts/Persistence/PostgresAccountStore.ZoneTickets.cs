using Npgsql;

namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    public HandoffTicket IssueZoneTicket(CharacterRecord character, string token, DateTimeOffset now, string zoneId)
    {
        ArgumentNullException.ThrowIfNull(character);
        byte[] hash = ZoneTickets.HashToken(token);
        DateTimeOffset issued = now;
        DateTimeOffset expires = now.Add(ZoneTickets.TicketTtl);
        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            using var tx = conn.BeginTransaction();
            NormalizedStoreWriter.IssueZoneTicket(
                conn,
                tx,
                hash,
                character.Account,
                character.Id,
                zoneId,
                issued,
                expires);
            tx.Commit();
        }

        return ZoneTickets.BuildTicket(character, token, now);
    }

    public ZoneTicketConsumeStatus TryConsumeZoneTicket(
        string token,
        string account,
        string zoneId,
        DateTimeOffset now,
        out ConsumedZoneTicket? consumed)
    {
        _ = now;
        byte[] hash;
        try
        {
            hash = ZoneTickets.HashToken(token);
        }
        catch (ArgumentException)
        {
            consumed = null;
            return ZoneTicketConsumeStatus.Invalid;
        }

        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            return NormalizedStoreWriter.TryConsumeZoneTicket(conn, hash, account, zoneId, out consumed);
        }
    }
}