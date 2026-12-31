using System.Collections.Concurrent;
using System.Diagnostics;
using Fineage.Accounts;
using Fineage.Accounts.Persistence;

namespace Fineage.Zone.World;

/// <summary>
/// Owns durable session lease heartbeats and releases (#1586). Enter confirmation runs on the caller's load thread;
/// this worker batches online refresh and logout releases.
/// </summary>
sealed class AccountSessionLeaseWorker : IDisposable
{
    internal static readonly TimeSpan ShutdownReleaseBudget = TimeSpan.FromSeconds(5);

    readonly IAccountStore? _store;
    readonly Action<string> _warn;
    readonly Action<string> _error;
    readonly object _gate = new();
    readonly ConcurrentDictionary<int, AccountSessionLeaseOnlineSession> _online = new();
    readonly ConcurrentQueue<AccountSessionLeaseOnlineSession> _stolenSessions = new();
    readonly Queue<ReleaseWork> _releases = new();
    int _running;
    long _lastRefreshCompletedTicks;
    long _stallAlarmTicks;
    Thread? _thread;
    Thread? _stallWatchdog;

    public AccountSessionLeaseWorker(IAccountStore? store, Action<string>? warn = null, Action<string>? error = null)
    {
        _store = store;
        _warn = warn ?? ZoneLog.Warn;
        _error = error ?? ZoneLog.Error;
    }

    public void Start()
    {
        if (_store == null)
            return;
        lock (_gate)
        {
            if (_running == 1)
                return;
            _running = 1;
            _lastRefreshCompletedTicks = Stopwatch.GetTimestamp();
            _thread = new Thread(Loop)
            {
                IsBackground = true,
                Name = "fineage-account-session-lease"
            };
            _thread.Start();
            _stallWatchdog = new Thread(StallWatchdogLoop)
            {
                IsBackground = true,
                Name = "fineage-account-session-lease-watchdog"
            };
            _stallWatchdog.Start();
        }
    }

    public void Dispose()
    {
        Volatile.Write(ref _running, 0);
        lock (_gate)
            Monitor.PulseAll(_gate);

        DrainReleasesForShutdown(ShutdownReleaseBudget);
        _thread?.Join(ShutdownReleaseBudget + TimeSpan.FromSeconds(1));
        _stallWatchdog?.Join(TimeSpan.FromSeconds(2));
    }

    public void TrackOnline(ZoneSession session)
    {
        if (session.ObjectId <= 0 || !session.HasValidSessionFence)
            return;
        _online[session.ObjectId] = new AccountSessionLeaseOnlineSession(
            session.Account,
            session.ObjectId,
            session.SessionFence);
    }

    public void UntrackOnline(int objectId, AccountSessionFence fence)
    {
        if (objectId <= 0 || !fence.IsValid)
            return;
        if (!_online.TryGetValue(objectId, out AccountSessionLeaseOnlineSession tracked))
            return;
        if (tracked.Fence.SessionId == fence.SessionId && tracked.Fence.Generation == fence.Generation)
            _online.TryRemove(objectId, out _);
    }

    /// <summary>Runs on the enter/load thread, not the lease worker (#1586 Batch 44).</summary>
    public Task<AccountSessionLeaseEnterResult> ConfirmEnterAsync(ZoneSession session, CancellationToken ct)
    {
        if (_store == null || session.ObjectId <= 0 || !session.HasValidSessionFence)
            return Task.FromResult(new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused));

        ct.ThrowIfCancellationRequested();
        return Task.FromResult(
            _store.TryConfirmAccountSessionLeaseAtEnter(session.Account, session.ObjectId, session.SessionFence));
    }

    public void ReleaseAndWait(string account, int objectId, AccountSessionFence fence, TimeSpan budget)
    {
        if (_store == null || objectId <= 0 || !fence.IsValid)
            return;

        if (AccountsSimulationThreadGuard.Active)
        {
            throw new InvalidOperationException(
                "session lease release must not block the simulation thread (#1586)");
        }

        lock (_gate)
        {
            if (Volatile.Read(ref _running) == 0)
            {
                if (TryReleaseWithRetry(account, objectId, fence))
                    UntrackOnline(objectId, fence);
                return;
            }
        }

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            if (Volatile.Read(ref _running) == 0)
            {
                if (TryReleaseWithRetry(account, objectId, fence))
                    UntrackOnline(objectId, fence);
                return;
            }

            _releases.Enqueue(new ReleaseWork(account, objectId, fence, done));
            Monitor.Pulse(_gate);
        }

        if (!done.Task.Wait(budget))
            _warn($"session lease release wait timed out character={objectId} account={account} generation={fence.Generation}");
    }

    public int DrainStolenSessions(ZoneWorld world)
    {
        int kicked = 0;
        while (_stolenSessions.TryDequeue(out AccountSessionLeaseOnlineSession stolen))
        {
            if (world.EndSessionForStolenLease(stolen.CharacterId, stolen.Fence))
                kicked++;
        }

        return kicked;
    }

    void Loop()
    {
        long refreshPeriodTicks = ToStopwatchTicks(CharacterSessionLease.RefreshPeriodMs);
        long refreshRetryTicks = ToStopwatchTicks(CharacterSessionLease.RefreshRetryAfterMs);
        long nextRefresh = Stopwatch.GetTimestamp() + refreshPeriodTicks;
        while (Volatile.Read(ref _running) == 1)
        {
            long waitUntil = nextRefresh;
            List<ReleaseWork> releaseBatch = [];
            lock (_gate)
            {
                while (_running == 1 && _releases.Count == 0 && Stopwatch.GetTimestamp() < waitUntil)
                {
                    int remainingMs = MillisecondsUntil(waitUntil);
                    if (remainingMs <= 0)
                        break;
                    Monitor.Wait(_gate, remainingMs);
                }

                while (_releases.Count > 0)
                    releaseBatch.Add(_releases.Dequeue());
            }

            foreach (ReleaseWork work in releaseBatch)
                RunRelease(work);

            if (Volatile.Read(ref _running) == 0)
                break;

            long now = Stopwatch.GetTimestamp();
            if (now >= nextRefresh)
            {
                bool refreshed = TryRefreshAllOnline();
                nextRefresh = refreshed
                    ? now + refreshPeriodTicks
                    : now + refreshRetryTicks;
            }
        }
    }

    void StallWatchdogLoop()
    {
        long stallAlarmTicks = ToStopwatchTicks(CharacterSessionLease.WorkerStallAlarmAfterMs);
        while (Volatile.Read(ref _running) == 1)
        {
            Thread.Sleep(1_000);
            if (_online.IsEmpty)
                continue;
            long now = Stopwatch.GetTimestamp();
            MaybeAlarmWorkerStalled(now, stallAlarmTicks);
        }
    }

    void RunRelease(ReleaseWork work)
    {
        try
        {
            if (_store != null && TryReleaseWithRetry(work.Account, work.ObjectId, work.Fence))
                UntrackOnline(work.ObjectId, work.Fence);
        }
        catch (Exception ex)
        {
            _warn(
                $"session lease release threw character={work.ObjectId} account={work.Account}: {ex.GetType().Name}: {ex.Message}");
        }
        finally
        {
            work.Completion.TrySetResult(true);
        }
    }

    bool TryReleaseWithRetry(string account, int objectId, AccountSessionFence fence)
    {
        if (_store == null)
            return false;
        try
        {
            if (_store.TryReleaseAccountSessionLease(account, objectId, fence))
                return true;
            return false;
        }
        catch (Exception ex)
        {
            _warn(
                $"session lease release retry after error character={objectId} account={account}: {ex.GetType().Name}: {ex.Message}");
            try
            {
                return _store.TryReleaseAccountSessionLease(account, objectId, fence);
            }
            catch (Exception retry)
            {
                _warn(
                    $"session lease release failed character={objectId} account={account} generation={fence.Generation}: {retry.GetType().Name}: {retry.Message}");
                return false;
            }
        }
    }

    bool TryRefreshAllOnline()
    {
        if (_store == null)
            return true;

        var sessions = _online.Values.ToArray();
        if (sessions.Length == 0)
        {
            Volatile.Write(ref _lastRefreshCompletedTicks, Stopwatch.GetTimestamp());
            return true;
        }

        try
        {
            IReadOnlyList<AccountSessionLeaseOnlineSession> refused =
                _store.RefreshAccountSessionLeasesOnline(sessions);
            foreach (AccountSessionLeaseOnlineSession stolen in refused)
                _stolenSessions.Enqueue(stolen);
            Volatile.Write(ref _lastRefreshCompletedTicks, Stopwatch.GetTimestamp());
            Volatile.Write(ref _stallAlarmTicks, 0);
            return true;
        }
        catch (Exception ex)
        {
            _warn($"session lease batch refresh failed: {ex.GetType().Name}: {ex.Message}");
            return false;
        }
    }

    void DrainReleasesForShutdown(TimeSpan budget)
    {
        long deadline = Stopwatch.GetTimestamp() + (long)(budget.TotalSeconds * Stopwatch.Frequency);
        while (Stopwatch.GetTimestamp() < deadline)
        {
            List<ReleaseWork> batch = [];
            lock (_gate)
            {
                while (_releases.Count > 0)
                    batch.Add(_releases.Dequeue());
            }

            if (batch.Count == 0)
                return;

            foreach (ReleaseWork work in batch)
                RunRelease(work);
        }

        lock (_gate)
        {
            while (_releases.Count > 0)
            {
                ReleaseWork work = _releases.Dequeue();
                work.Completion.TrySetResult(false);
                _warn(
                    $"session lease release abandoned on shutdown character={work.ObjectId} account={work.Account} generation={work.Fence.Generation}");
            }
        }
    }

    void MaybeAlarmWorkerStalled(long now, long stallAlarmTicks)
    {
        if (_online.IsEmpty)
            return;
        long last = Volatile.Read(ref _lastRefreshCompletedTicks);
        if (now - last < stallAlarmTicks)
            return;
        long priorAlarm = Interlocked.Exchange(ref _stallAlarmTicks, now);
        if (priorAlarm != 0 && now - priorAlarm < stallAlarmTicks)
            return;
        _error(
            $"ALARM account session lease worker stalled: no successful refresh for {Stopwatch.GetElapsedTime(last).TotalSeconds:F0}s while {_online.Count} player(s) online; leases may expire together (#1586)");
    }

    static long ToStopwatchTicks(long milliseconds) =>
        (long)(milliseconds / 1000d * Stopwatch.Frequency);

    static int MillisecondsUntil(long deadlineTicks)
    {
        double remainingMs = Stopwatch.GetElapsedTime(Stopwatch.GetTimestamp(), deadlineTicks).TotalMilliseconds;
        if (remainingMs <= 0)
            return 0;
        return remainingMs >= int.MaxValue ? int.MaxValue : (int)Math.Ceiling(remainingMs);
    }

    sealed record ReleaseWork(string Account, int ObjectId, AccountSessionFence Fence, TaskCompletionSource<bool> Completion);
}