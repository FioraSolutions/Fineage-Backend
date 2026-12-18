using Npgsql;

namespace Fineage.Accounts;

public sealed partial class PostgresAccountStore
{
    public HandoffTicket IssueZoneTicket(CharacterRecord character, string token, DateTimeOffset now, string zoneId)
    {
        ArgumentNullException.ThrowIfNull(character);
        string validZoneId = ZoneTicketIds.Require(zoneId);
        byte[] hash = ZoneTickets.HashToken(token);
        long expiresUnix;
        using (EnterPersist())
        {
            using var conn = _dataSource.OpenConnection();
            using var tx = conn.BeginTransaction();
            expiresUnix = NormalizedStoreWriter.IssueZoneTicket(
                conn,
                tx,
                hash,
                character.Account,
                character.Id,
                validZoneId);
            tx.Commit();
        }

        return ZoneTickets.BuildTicket(character, token, expiresUnix);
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
            var status = NormalizedStoreWriter.TryConsumeZoneTicket(conn, hash, account, zoneId, out consumed);
            if (status == ZoneTicketConsumeStatus.Ok && consumed != null && consumed.SessionFence.IsValid)
            {
                long nowUnixMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                _inner.MirrorAccountSessionLease(
                    consumed.Account,
                    consumed.CharacterId,
                    zoneId,
                    consumed.SessionFence,
                    nowUnixMs);
            }

            return status;
        }
    }
}