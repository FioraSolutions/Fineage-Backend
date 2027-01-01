namespace Fineage.Accounts;

/// <summary>How <see cref="AccountSessionFenceForPersist.Resolve"/> classifies a durable write's session fence.</summary>
public enum AccountSessionFencePersistStatus
{
    /// <summary>Write with <see cref="AccountSessionFencePersistResult.Fence"/> (captured fence refreshed).</summary>
    Ready,

    /// <summary>Write without a session fence (logout / lease gone / offline evict flush).</summary>
    Offline,

    /// <summary>Do not write; another session owns the lease. Never adopt the active fence.</summary>
    Superseded,
}

public readonly record struct AccountSessionFencePersistResult(
    AccountSessionFence Fence,
    AccountSessionFencePersistStatus Status);

/// <summary>
/// Shared fail-closed session fence resolution for economy owner bags, character snapshots, and pet bags (#1581 / #1601).
/// Only the captured fence may authorize a write; a stale capture never upgrades to the currently active lease.
/// </summary>
public static class AccountSessionFenceForPersist
{
    public static AccountSessionFencePersistResult ResolveEconomyOwnerBag(
        IAccountStore store,
        string account,
        int characterId,
        AccountSessionFence captured,
        bool logoutOfflineWhenStale) =>
        Resolve(
            store,
            account,
            characterId,
            captured,
            propagateInvalidCaptured: false,
            logoutOfflineWhenStale,
            offlineDespiteActiveLease: logoutOfflineWhenStale);

    public static AccountSessionFencePersistResult ResolveCharacterSnapshot(
        IAccountStore store,
        string account,
        int ownerId,
        AccountSessionFence captured,
        bool allowOfflineWhenStale) =>
        Resolve(
            store,
            account,
            ownerId,
            captured,
            propagateInvalidCaptured: true,
            allowOfflineWhenStale,
            offlineDespiteActiveLease: false);

    static AccountSessionFencePersistResult Resolve(
        IAccountStore store,
        string account,
        int ownerId,
        AccountSessionFence captured,
        bool propagateInvalidCaptured,
        bool offlineWhenStale,
        bool offlineDespiteActiveLease)
    {
        if (store == null)
            throw new ArgumentNullException(nameof(store));
        if (!captured.IsValid)
        {
            if (propagateInvalidCaptured)
                return new AccountSessionFencePersistResult(captured, AccountSessionFencePersistStatus.Ready);
            return ClassifyInvalidCaptured(store, account, ownerId, offlineWhenStale, offlineDespiteActiveLease, captured);
        }

        if (store.TryRefreshAccountSessionLease(account, captured))
            return new AccountSessionFencePersistResult(captured, AccountSessionFencePersistStatus.Ready);

        if (store.TryGetActiveSessionFence(account, ownerId, out AccountSessionFence active)
            && active.IsValid
            && active.SessionId == captured.SessionId
            && active.Generation == captured.Generation
            && store.TryRefreshAccountSessionLease(account, active))
        {
            return new AccountSessionFencePersistResult(captured, AccountSessionFencePersistStatus.Ready);
        }

        return ClassifyStaleCapture(store, account, ownerId, offlineWhenStale, offlineDespiteActiveLease);
    }

    static AccountSessionFencePersistResult ClassifyInvalidCaptured(
        IAccountStore store,
        string account,
        int ownerId,
        bool offlineWhenStale,
        bool offlineDespiteActiveLease,
        AccountSessionFence captured)
    {
        if (HasActiveLease(store, account, ownerId))
        {
            if (offlineWhenStale && offlineDespiteActiveLease)
                return Offline();
            return Superseded();
        }

        if (offlineWhenStale)
            return Offline();
        return new AccountSessionFencePersistResult(captured, AccountSessionFencePersistStatus.Ready);
    }

    static AccountSessionFencePersistResult ClassifyStaleCapture(
        IAccountStore store,
        string account,
        int ownerId,
        bool offlineWhenStale,
        bool offlineDespiteActiveLease)
    {
        if (HasActiveLease(store, account, ownerId))
        {
            if (offlineDespiteActiveLease && offlineWhenStale)
                return Offline();
            return Superseded();
        }
        if (offlineWhenStale)
            return Offline();
        return Offline();
    }

    static bool HasActiveLease(IAccountStore store, string account, int ownerId) =>
        store.TryGetActiveSessionFence(account, ownerId, out AccountSessionFence active) && active.IsValid;

    static AccountSessionFencePersistResult Offline() =>
        new(default, AccountSessionFencePersistStatus.Offline);

    static AccountSessionFencePersistResult Superseded() =>
        new(default, AccountSessionFencePersistStatus.Superseded);

    /// <summary>
    /// Refreshes the captured lease, or the active row when it still matches the capture (enter / move heartbeat).
    /// </summary>
    public static bool TryValidateAndRefreshSessionLease(
        IAccountStore store,
        string account,
        int ownerId,
        AccountSessionFence captured)
    {
        if (store == null)
            throw new ArgumentNullException(nameof(store));
        if (!captured.IsValid)
            return false;
        if (store.TryRefreshAccountSessionLease(account, captured))
            return true;
        if (store.TryGetActiveSessionFence(account, ownerId, out AccountSessionFence active)
            && active.IsValid
            && active.SessionId == captured.SessionId
            && active.Generation == captured.Generation
            && store.TryRefreshAccountSessionLease(account, active))
            return true;
        return false;
    }

    /// <summary>True when another session owns the lease for this character.</summary>
    public static bool IsCapturedLeaseSuperseded(
        IAccountStore store,
        string account,
        int ownerId,
        AccountSessionFence captured)
    {
        if (store == null)
            throw new ArgumentNullException(nameof(store));
        if (!captured.IsValid)
            return false;
        if (!store.TryGetActiveSessionFence(account, ownerId, out AccountSessionFence active) || !active.IsValid)
            return false;
        return active.SessionId != captured.SessionId || active.Generation != captured.Generation;
    }
}