using System.Collections.Concurrent;
using Fineage.Game.Punishment;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    sealed class MemoryZoneTicketRow
    {
        public required string Account { get; init; }
        public required int CharacterId { get; init; }
        public required string ZoneId { get; init; }
        public required DateTimeOffset ExpiresAt { get; init; }
        public DateTimeOffset? ConsumedAt { get; set; }
    }

    readonly ConcurrentDictionary<string, MemoryZoneTicketRow> _zoneTickets = new(StringComparer.Ordinal);

    public HandoffTicket IssueZoneTicket(CharacterRecord character, string token, DateTimeOffset now, string zoneId)
    {
        ArgumentNullException.ThrowIfNull(character);
        byte[] hash = ZoneTickets.HashToken(token);
        string key = Convert.ToHexString(hash);
        var expires = now.Add(ZoneTickets.TicketTtl);
        _zoneTickets[key] = new MemoryZoneTicketRow
        {
            Account = character.Account,
            CharacterId = character.Id,
            ZoneId = zoneId,
            ExpiresAt = expires
        };
        PruneExpiredZoneTickets(now);
        return ZoneTickets.BuildTicket(character, token, now);
    }

    public ZoneTicketConsumeStatus TryConsumeZoneTicket(
        string token,
        string account,
        string zoneId,
        DateTimeOffset now,
        out ConsumedZoneTicket? consumed)
    {
        consumed = null;
        byte[] hash;
        try
        {
            hash = ZoneTickets.HashToken(token);
        }
        catch (ArgumentException)
        {
            return ZoneTicketConsumeStatus.Invalid;
        }

        string key = Convert.ToHexString(hash);
        lock (_gate)
        {
            if (!_zoneTickets.TryGetValue(key, out MemoryZoneTicketRow? row))
                return ZoneTicketConsumeStatus.Invalid;
            if (row.ConsumedAt != null)
                return ZoneTicketConsumeStatus.Invalid;
            string loginAccount = AccountLoginNames.Require(account);
            if (!AccountLoginNames.Equals(row.Account, loginAccount) || row.ZoneId != zoneId)
                return ZoneTicketConsumeStatus.Invalid;
            if (now >= row.ExpiresAt)
                return ZoneTicketConsumeStatus.Expired;

            var character = FindById(loginAccount, row.CharacterId);
            if (character == null || character.IsPendingDelete)
                return ZoneTicketConsumeStatus.Invalid;

            long nowUnixMs = now.ToUnixTimeMilliseconds();
            if (AccountLoginBanRules.IsBanned(WorldStatePunishments.RequireLoad(this), loginAccount, nowUnixMs, out _))
                return ZoneTicketConsumeStatus.AccountBanned;

            row.ConsumedAt = now;
            consumed = new ConsumedZoneTicket(loginAccount, row.CharacterId, row.ExpiresAt.ToUnixTimeSeconds());
            return ZoneTicketConsumeStatus.Ok;
        }
    }

    void PruneExpiredZoneTickets(DateTimeOffset now)
    {
        DateTimeOffset cutoff = now.AddHours(-1);
        foreach (var entry in _zoneTickets)
        {
            if (entry.Value.ExpiresAt < cutoff)
                _zoneTickets.TryRemove(entry.Key, out _);
        }
    }
}