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

    /// <summary>
    /// Writes a durable-confirmed fence into the mirror; never downgrades a strictly higher generation (#1586 Batch 47).
    /// </summary>
    internal bool TryGetAccountSessionLeaseZone(string account, out string zoneId)
    {
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
        {
            if (_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row))
            {
                zoneId = row.ZoneId;
                return true;
            }
        }

        zoneId = "";
        return false;
    }

    internal bool TryApplyDurableSessionLeaseMirror(
        string account,
        int characterId,
        AccountSessionFence confirmed,
        long heartbeatMs,
        string? zoneId = null)
    {
        if (!confirmed.IsValid)
            return false;
        string loginAccount = AccountLoginNames.Require(account);
        using (EnterStore())
            return TryApplyDurableSessionLeaseMirrorLocked(loginAccount, characterId, confirmed, heartbeatMs, zoneId);
    }

    bool TryApplyDurableSessionLeaseMirrorLocked(
        string loginAccount,
        int characterId,
        AccountSessionFence confirmed,
        long heartbeatMs,
        string? zoneId)
    {
        if (!confirmed.IsValid)
            return false;
        if (FindCharacter(loginAccount, characterId) == null)
            return false;

        if (_accountSessionLeases.TryGetValue(loginAccount, out AccountSessionLeaseRow? row))
        {
            if (row.Generation > confirmed.Generation)
                return true;
            if (row.SessionId == confirmed.SessionId
                && row.Generation == confirmed.Generation
                && row.CharacterId == characterId)
            {
                row.HeartbeatMs = heartbeatMs;
                MirrorCharacterFence(loginAccount, characterId, row.ZoneId, confirmed.SessionId, confirmed.Generation, heartbeatMs);
                Save();
                return true;
            }
        }

        string resolvedZone = !string.IsNullOrWhiteSpace(zoneId)
            ? ZoneTicketIds.Require(zoneId)
            : _accountSessionLeases.TryGetValue(loginAccount, out row)
                ? row.ZoneId
                : FindCharacter(loginAccount, characterId)!.SessionOwner
                  ?? ZoneTicketIds.Require("zone-1");
        if (row != null && row.CharacterId != characterId)
            ClearCharacterFence(loginAccount, row.CharacterId);

        _accountSessionLeases[loginAccount] = new AccountSessionLeaseRow
        {
            Account = loginAccount,
            CharacterId = characterId,
            ZoneId = resolvedZone,
            SessionId = confirmed.SessionId,
            Generation = confirmed.Generation,
            HeartbeatMs = heartbeatMs,
        };
        MirrorCharacterFence(loginAccount, characterId, resolvedZone, confirmed.SessionId, confirmed.Generation, heartbeatMs);
        Save();
        return true;
    }

    /// <inheritdoc />
    public AccountSessionLeaseEnterResult TryConfirmAccountSessionLeaseAtEnter(
        string account,
        int characterId,
        AccountSessionFence fence)
    {
        if (!fence.IsValid)
            return new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused);

        if (AccountSessionLeaseMirror.ShouldRefuseEnterFromMirror(this, account, characterId, fence))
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
    public IReadOnlyList<AccountSessionLeaseOnlineSession> RefreshAccountSessionLeasesOnline(
        IReadOnlyList<AccountSessionLeaseOnlineSession> sessions)
    {
        ArgumentNullException.ThrowIfNull(sessions);
        if (sessions.Count == 0)
            return [];

        var ordered = sessions.OrderBy(static s => s.CharacterId).ToList();
        var refused = new List<AccountSessionLeaseOnlineSession>();
        var touches = new List<(string Account, AccountSessionFence Fence)>(ordered.Count);
        var touchSessions = new List<AccountSessionLeaseOnlineSession>(ordered.Count);

        using (EnterStore())
        {
            foreach (var session in ordered)
            {
                if (!session.Fence.IsValid || FindCharacter(session.Account, session.CharacterId) == null)
                {
                    refused.Add(session);
                    continue;
                }

                touches.Add((session.Account, session.Fence));
                touchSessions.Add(session);
            }

            HashSet<(string Account, AccountSessionFence Fence)> refreshed =
                RefreshAccountSessionLeasesLockedReturning(touches);
            foreach (var session in touchSessions)
            {
                if (!refreshed.Contains((session.Account, session.Fence)))
                {
                    refused.Add(session);
                    continue;
                }

                long now = NowUnixMs();
                if (!TryApplyDurableSessionLeaseMirrorLocked(
                        AccountLoginNames.Require(session.Account),
                        session.CharacterId,
                        session.Fence,
                        now,
                        zoneId: null))
                    refused.Add(session);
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

        return RefreshAccountSessionLeasesLockedReturning(touches).Count;
    }

    HashSet<(string Account, AccountSessionFence Fence)> RefreshAccountSessionLeasesLockedReturning(
        IReadOnlyList<(string Account, AccountSessionFence Fence)> leases)
    {
        var refreshed = new HashSet<(string Account, AccountSessionFence Fence)>();
        if (leases.Count == 0)
            return refreshed;
        long now = NowUnixMs();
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
            refreshed.Add((account, fence));
        }

        if (refreshed.Count > 0)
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