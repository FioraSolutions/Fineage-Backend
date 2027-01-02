using System.Collections.Concurrent;
using System.Diagnostics;
using Fineage.Accounts;

namespace Fineage.Zone.World;

/// <summary>
/// Single-threaded account session lease heartbeat, validation, and release. The simulation step only
/// <see cref="QueueHeartbeat"/>; every other caller blocks until the worker runs the store operation (#1586).
/// </summary>
internal sealed class AccountSessionLeaseService
{
    readonly IAccountStore? _store;
    readonly BlockingCollection<LeaseWork> _queue;
    readonly HashSet<string> _pendingHeartbeatAccounts = new(StringComparer.OrdinalIgnoreCase);
    readonly object _heartbeatGate = new();
    Thread? _thread;
    int _running;

    public AccountSessionLeaseService(IAccountStore? store)
    {
        _store = store;
        _queue = new BlockingCollection<LeaseWork>();
    }

    public bool IsRunning => Volatile.Read(ref _running) == 1;

    public int LastWorkerThreadId { get; private set; }

    public void Start()
    {
        if (_store == null)
            return;
        if (Interlocked.CompareExchange(ref _running, 1, 0) == 1)
            return;
        _thread = new Thread(Loop)
        {
            IsBackground = true,
            Name = "fineage-account-session-lease",
        };
        _thread.Start();
    }

    public void Stop()
    {
        if (_store == null)
            return;
        if (Interlocked.CompareExchange(ref _running, 0, 1) == 0)
            return;
        _queue.Add(LeaseWork.Stop);
        var thread = _thread;
        if (thread is { IsAlive: true })
            thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        while (_queue.TryTake(out _))
        {
        }
    }

    /// <summary>Fire-and-forget heartbeat while the player moves; coalesced to one pending refresh per account.</summary>
    public void QueueHeartbeat(string account, int characterId, AccountSessionFence fence)
    {
        if (_store == null || characterId <= 0 || !fence.IsValid)
            return;
        Start();
        if (Volatile.Read(ref _running) != 1)
            return;
        lock (_heartbeatGate)
        {
            if (!_pendingHeartbeatAccounts.Add(account))
                return;
        }

        _queue.Add(LeaseWork.Heartbeat(account, characterId, fence));
    }

    /// <summary>Enter-time fence check; blocks the caller until the worker validates the lease.</summary>
    public void RequireValid(string account, int characterId, AccountSessionFence fence, string sessionOwner)
    {
        if (_store == null)
            return;
        if (characterId <= 0)
            throw new InvalidOperationException($"session lease missing for character {characterId}");
        if (!fence.IsValid)
            throw new InvalidOperationException($"session fence missing for account {account}");

        bool ok = Invoke(store =>
            AccountSessionFenceForPersist.TryValidateAndRefreshSessionLease(store, account, characterId, fence));
        if (ok)
            return;

        Fineage.Accounts.Security.SecurityEventLog.Write(
            Fineage.Accounts.Security.SecurityEvent.SessionLeaseRefused(
                Fineage.Accounts.Security.SecurityEventSurfaces.ZoneAdmin,
                account,
                characterId,
                sessionOwner));
        ZoneLog.Warn(
            $"session fence rejected character={characterId} account={account} generation={fence.Generation} zone={sessionOwner}");
        throw new InvalidOperationException(
            $"session fence rejected character={characterId} account={account} generation={fence.Generation}");
    }

    public bool TryRefresh(string account, int characterId, AccountSessionFence fence) =>
        _store == null
        || characterId <= 0
        || !fence.IsValid
        || Invoke(store =>
            AccountSessionFenceForPersist.TryValidateAndRefreshSessionLease(store, account, characterId, fence));

    public bool Release(string account, int characterId, AccountSessionFence fence)
    {
        if (_store == null || characterId <= 0 || !fence.IsValid)
            return false;
        return Invoke(store => store.TryReleaseAccountSessionLease(account, characterId, fence));
    }

    public bool IsCapturedLeaseSuperseded(string account, int characterId, AccountSessionFence captured) =>
        _store != null
        && characterId > 0
        && captured.IsValid
        && Invoke(store =>
            AccountSessionFenceForPersist.IsCapturedLeaseSuperseded(store, account, characterId, captured));

    public bool Drain(TimeSpan budget)
    {
        if (_store == null)
            return true;
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        while (Volatile.Read(ref _running) == 1)
        {
            lock (_heartbeatGate)
            {
                if (_queue.Count == 0 && _pendingHeartbeatAccounts.Count == 0)
                    return true;
            }

            if (Stopwatch.GetTimestamp() >= deadline)
                return false;
            Thread.Sleep(2);
        }

        return true;
    }

    T Invoke<T>(Func<IAccountStore, T> work)
    {
        Start();
        if (_store == null)
            throw new InvalidOperationException("account store is not configured");
        if (Thread.CurrentThread == _thread)
            return work(_store);

        var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        _queue.Add(new SyncLeaseWork<T>(work, tcs));
        return tcs.Task.GetAwaiter().GetResult();
    }

    void Loop()
    {
        LastWorkerThreadId = Environment.CurrentManagedThreadId;
        try
        {
            foreach (LeaseWork item in _queue.GetConsumingEnumerable())
            {
                if (ReferenceEquals(item, LeaseWork.Stop))
                    return;
                try
                {
                    item.Run(_store!, _heartbeatGate, _pendingHeartbeatAccounts);
                }
                catch (Exception ex)
                {
                    item.Fail(ex);
                }
            }
        }
        finally
        {
            LastWorkerThreadId = 0;
        }
    }

    abstract class LeaseWork
    {
        public static readonly LeaseWork Stop = new StopWork();

        public abstract void Run(IAccountStore store, object heartbeatGate, HashSet<string> pendingHeartbeats);

        public virtual void Fail(Exception ex) { }

        public static LeaseWork Heartbeat(string account, int characterId, AccountSessionFence fence) =>
            new HeartbeatWork(account, characterId, fence);
    }

    sealed class StopWork : LeaseWork
    {
        public override void Run(IAccountStore store, object heartbeatGate, HashSet<string> pendingHeartbeats) { }
    }

    sealed class HeartbeatWork(string account, int characterId, AccountSessionFence fence) : LeaseWork
    {
        public override void Run(IAccountStore store, object heartbeatGate, HashSet<string> pendingHeartbeats)
        {
            try
            {
                AccountSessionFenceForPersist.TryValidateAndRefreshSessionLease(store, account, characterId, fence);
            }
            finally
            {
                lock (heartbeatGate)
                    pendingHeartbeats.Remove(account);
            }
        }
    }

    sealed class SyncLeaseWork<T>(Func<IAccountStore, T> fn, TaskCompletionSource<T> tcs) : LeaseWork
    {
        public override void Run(IAccountStore store, object heartbeatGate, HashSet<string> pendingHeartbeats) =>
            tcs.TrySetResult(fn(store));

        public override void Fail(Exception ex) => tcs.TrySetException(ex);
    }
}