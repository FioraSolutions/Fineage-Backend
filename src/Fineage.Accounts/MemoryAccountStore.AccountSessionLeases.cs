using Fineage.Game.Economy;
using Fineage.Game.Punishment;

namespace Fineage.Accounts;

public sealed partial class MemoryAccountStore
{
    sealed class AccountSessionLeaseRow
    {
        public required string Account { get; init; }
        public int CharacterId { get; set; }
        public required string ZoneId { get; set; }
        public Guid SessionId { get; set; }
        public long Generation { get; set; }
        public long HeartbeatMs { get; set; }
    }

    readonly Dictionary<string, AccountSessionLeaseRow> _accountSessionLeases =
        new(StringComparer.OrdinalIgnoreCase);

    public AccountSessionLeaseAcquireStatus TryAcquireAccountSessionLease(
        string account,
        int characterId,
        string zoneId,
        Guid sessionId,
        AccountSessionLeaseCaptureMode mode,
        out AccountSessionFence fence)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zoneId);
        if (sessionId == Guid.Empty)
            throw new ArgumentException("session id is required", nameof(sessionId));
        string loginAccount = AccountLoginNames.Require(account);
        string validZone = ZoneTicketIds.Require(zoneId);
        using (EnterStore())
        {
            long now = NowUnixMs();
            if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row))
            {
                row = new AccountSessionLeaseRow
                {
                    Account = loginAccount,
                    CharacterId = characterId,
                    ZoneId = validZone,
                    SessionId = sessionId,
                    Generation = 1,
                    HeartbeatMs = now,
                };
                _accountSessionLeases[loginAccount] = row;
                MirrorCharacterFence(loginAccount, characterId, validZone, sessionId, 1, now);
                fence = new AccountSessionFence(sessionId, 1);
                Save();
                return AccountSessionLeaseAcquireStatus.Acquired;
            }

            bool fresh = now - row.HeartbeatMs < CharacterSessionLease.LengthMs;
            if (fresh && row.SessionId != sessionId && mode == AccountSessionLeaseCaptureMode.Exclusive)
            {
                fence = default;
                return AccountSessionLeaseAcquireStatus.HeldByOtherSession;
            }

            if (fresh
                && mode == AccountSessionLeaseCaptureMode.HandoffTicket
                && !string.Equals(row.ZoneId, validZone, StringComparison.Ordinal))
            {
                fence = default;
                return AccountSessionLeaseAcquireStatus.HeldByOtherZone;
            }

            if (row.CharacterId != characterId)
                ClearCharacterFence(loginAccount, row.CharacterId);

            row.CharacterId = characterId;
            row.ZoneId = validZone;
            row.SessionId = sessionId;
            row.Generation += 1;
            row.HeartbeatMs = now;
            MirrorCharacterFence(loginAccount, characterId, validZone, sessionId, row.Generation, now);
            fence = new AccountSessionFence(sessionId, row.Generation);
            Save();
            return AccountSessionLeaseAcquireStatus.Acquired;
        }
    }

    internal void MirrorAccountSessionLease(
        string account,
        int characterId,
        string zoneId,
        AccountSessionFence fence,
        long heartbeatMs)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(zoneId);
        if (!fence.IsValid)
            throw new ArgumentException("session fence must be valid", nameof(fence));
        string loginAccount = AccountLoginNames.Require(account);
        string validZone = ZoneTicketIds.Require(zoneId);
        using (EnterStore())
        {
            if (_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? existing)
                && existing.CharacterId != characterId)
            {
                ClearCharacterFence(loginAccount, existing.CharacterId);
            }

            _accountSessionLeases[loginAccount] = new AccountSessionLeaseRow
            {
                Account = loginAccount,
                CharacterId = characterId,
                ZoneId = validZone,
                SessionId = fence.SessionId,
                Generation = fence.Generation,
                HeartbeatMs = heartbeatMs,
            };
            if (FindCharacter(loginAccount, characterId) != null)
                MirrorCharacterFence(loginAccount, characterId, validZone, fence.SessionId, fence.Generation, heartbeatMs);
            Save();
        }
    }

    public bool TryGetActiveSessionFence(string account, int characterId, out AccountSessionFence fence)
    {
        fence = default;
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row)
                || row.CharacterId != characterId)
                return false;
            fence = new AccountSessionFence(row.SessionId, row.Generation);
            return fence.IsValid;
        }
    }

    public bool TryRefreshAccountSessionLease(string account, AccountSessionFence fence)
    {
        if (!fence.IsValid)
            return false;
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            bool refreshed = TryRefreshAccountSessionLeaseLocked(loginAccount, fence);
            if (refreshed)
                Save();
            return refreshed;
        }
    }

    /// <inheritdoc />
    public AccountSessionLeaseEnterResult TryConfirmAccountSessionLeaseAtEnter(
        string account,
        int characterId,
        AccountSessionFence fence)
    {
        if (!fence.IsValid)
            return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused);

        if (TryGetActiveSessionFence(account, characterId, out AccountSessionFence mirror)
            && mirror.IsValid
            && (mirror.SessionId != fence.SessionId || mirror.Generation != fence.Generation))
            return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.MirrorRefused);

        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row)
                || row.CharacterId != characterId
                || row.SessionId != fence.SessionId
                || row.Generation != fence.Generation)
                return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused);

            long now = NowUnixMs();
            row.HeartbeatMs = now;
            MirrorCharacterFence(loginAccount, characterId, row.ZoneId, fence.SessionId, fence.Generation, now);
            Save();
            return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.Confirmed);
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<int> RefreshAccountSessionLeasesOnline(IReadOnlyList<AccountSessionLeaseOnlineSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        if (sessions.Count == 0)
            return [];

        var touches = new List<(string Account, AccountSessionFence Fence)>(sessions.Count);
        foreach (var session in sessions)
        {
            if (session.Fence.IsValid)
                touches.Add((session.Account, session.Fence));
        }

        using (EnterStore())
        {
            _ = RefreshAccountSessionLeasesLocked(touches);
            var refused = new List<int>();
            foreach (var session in sessions)
            {
                if (!session.Fence.IsValid)
                {
                    refused.Add(session.CharacterId);
                    continue;
                }

                string loginAccount = AccountLoginNames.Require(session.Account);
                if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row)
                    || row.CharacterId != session.CharacterId
                    || row.SessionId != session.Fence.SessionId
                    || row.Generation != session.Fence.Generation
                    || !AccountSessionLeaseClock.IsHeartbeatFresh(row.HeartbeatMs))
                    refused.Add(session.CharacterId);
            }

            return refused;
        }
    }

    /// <summary>Caller holds <see cref="EnterStore"/>; matches Postgres <c>RefreshAccountSessionLeasesBatch</c> inside economy commit.</summary>
    int RefreshAccountSessionLeasesBatch(IReadOnlyList<EconomyBagWrite> bags)
    {
        if (bags.Count == 0)
            return 0;
        var touches = new List<(string Account, AccountSessionFence Fence)>(bags.Count);
        foreach (var bag in bags)
        {
            bool touchesLease = bag.Inventory != null || bag.Warehouse != null || bag.Freight != null;
            if (!touchesLease || !bag.SessionFence.IsValid)
                continue;
            touches.Add((bag.Account, bag.SessionFence));
        }

        return RefreshAccountSessionLeasesLocked(touches);
    }

    int RefreshAccountSessionLeasesLocked(IReadOnlyList<(string Account, AccountSessionFence Fence)> leases)
    {
        if (leases.Count == 0)
            return 0;
        long now = NowUnixMs();
        int refreshed = 0;
        foreach (var (account, fence) in leases)
        {
            if (!fence.IsValid)
                continue;
            string loginAccount = AccountLoginNames.Require(account);
            if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row)
                || row.SessionId != fence.SessionId
                || row.Generation != fence.Generation)
                continue;
            row.HeartbeatMs = now;
            MirrorCharacterFence(loginAccount, row.CharacterId, row.ZoneId, fence.SessionId, fence.Generation, now);
            refreshed++;
        }

        if (refreshed > 0)
            Save();
        return refreshed;
    }

    bool TryRefreshAccountSessionLeaseLocked(string loginAccount, AccountSessionFence fence, long? heartbeatMs = null)
    {
        if (!fence.IsValid)
            return false;
        if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row)
            || row.SessionId != fence.SessionId
            || row.Generation != fence.Generation)
            return false;
        long now = heartbeatMs ?? NowUnixMs();
        row.HeartbeatMs = now;
        var character = FindCharacter(loginAccount, row.CharacterId);
        if (character != null)
        {
            character.SessionId = fence.SessionId;
            character.SessionGeneration = fence.Generation;
            character.SessionHeartbeatMs = now;
        }

        return true;
    }

    public bool TryReleaseAccountSessionLease(string account, int characterId, AccountSessionFence fence)
    {
        if (!fence.IsValid)
            return false;
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            if (!_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row)
                || row.SessionId != fence.SessionId
                || row.Generation != fence.Generation)
                return false;
            _accountSessionLeases.Remove(loginAccount);
            ClearCharacterFence(loginAccount, characterId);
            Save();
            return true;
        }
    }

    public int ReleaseAccountSessionLeasesForZones(IReadOnlyList<string> zoneIds)
    {
        ArgumentNullException.ThrowIfNull(zoneIds);
        if (zoneIds.Count == 0)
            return 0;
        var drop = zoneIds.ToHashSet(StringComparer.Ordinal);
        using (EnterStore())
        {
            int released = 0;
            foreach (string account in _accountSessionLeases.Keys.ToList())
            {
                if (!_accountSessionLeases.TryGetValue(account, out AccountSessionLeaseRow? row))
                    continue;
                if (!drop.Contains(row.ZoneId))
                    continue;
                _accountSessionLeases.Remove(account);
                ClearCharacterFence(account, row.CharacterId);
                released++;
            }

            if (released > 0)
                Save();
            return released;
        }
    }

    bool CharacterFenceMatches(CharacterDto character, AccountSessionFence fence) =>
        character.SessionId == fence.SessionId && character.SessionGeneration == fence.Generation;

    bool CharacterWriteAllowed(CharacterDto? character, AccountSessionFence fence) =>
        character != null && (!fence.IsValid || CharacterFenceMatches(character, fence));

    void MirrorCharacterFence(
        string account,
        int characterId,
        string zoneId,
        Guid sessionId,
        long generation,
        long heartbeatMs)
    {
        var character = FindCharacter(account, characterId);
        if (character == null)
            throw new InvalidOperationException($"character {characterId} missing for account {account}");
        character.SessionId = sessionId;
        character.SessionGeneration = generation;
        character.SessionOwner = zoneId;
        character.SessionHeartbeatMs = heartbeatMs;
    }

    void ClearCharacterFence(string account, int characterId)
    {
        var character = FindCharacter(account, characterId);
        if (character == null)
            return;
        character.SessionId = Guid.Empty;
        character.SessionGeneration = 0;
        character.SessionOwner = null;
        character.SessionHeartbeatMs = 0;
    }
}