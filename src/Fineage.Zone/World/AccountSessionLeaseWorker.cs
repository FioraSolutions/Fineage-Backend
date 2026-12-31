using System.Collections.Concurrent;
using System.Diagnostics;
using Fineage.Accounts;

namespace Fineage.Zone.World;

/// <summary>
/// Owns durable session lease heartbeats and releases (#1586). The simulation thread only tracks which characters are
/// online and drains stolen-lease kicks.
/// </summary>
sealed class AccountSessionLeaseWorker : IDisposable
{
    readonly IAccountStore? _store;
    readonly Action<string> _warn;
    readonly Action<string> _error;
    readonly object _gate = new();
    readonly ConcurrentDictionary<int, AccountSessionLeaseOnlineSession> _online = new();
    readonly ConcurrentQueue<int> _stolenSessions = new();
    readonly Queue<ReleaseWork> _releases = new();
    readonly Queue<EnterWork> _enter = new();
    int _running;
    long _lastRefreshCompletedTicks;
    long _stallAlarmTicks;
    Thread? _thread;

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
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_running == 0)
                return;
            _running = 0;
            Monitor.PulseAll(_gate);
        }

        _thread?.Join(TimeSpan.FromSeconds(5));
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

    public void UntrackOnline(int objectId) => _online.TryRemove(objectId, out _);

    public Task<AccountSessionLeaseEnterResult> ConfirmEnterAsync(ZoneSession session, CancellationToken ct)
    {
        if (_store == null || session.ObjectId <= 0 || !session.HasValidSessionFence)
            return Task.FromResult(new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused));

        if (Volatile.Read(ref _running) == 0)
            return Task.FromResult(
                _store.TryConfirmAccountSessionLeaseAtEnter(session.Account, session.ObjectId, session.SessionFence));

        var tcs = new TaskCompletionSource<AccountSessionLeaseEnterResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        ct.Register(static state => ((TaskCompletionSource<AccountSessionLeaseEnterResult>)state!).TrySetCanceled(), tcs);
        lock (_gate)
        {
            _enter.Enqueue(new EnterWork(session.Account, session.ObjectId, session.SessionFence, tcs));
            Monitor.Pulse(_gate);
        }

        return tcs.Task;
    }

    public void ReleaseAndWait(string account, int objectId, AccountSessionFence fence, TimeSpan budget)
    {
        if (_store == null || objectId <= 0 || !fence.IsValid)
            return;

        if (Volatile.Read(ref _running) == 0)
        {
            _ = _store.TryReleaseAccountSessionLease(account, objectId, fence);
            return;
        }

        var done = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate)
        {
            _releases.Enqueue(new ReleaseWork(account, objectId, fence, done));
            Monitor.Pulse(_gate);
        }

        if (!done.Task.Wait(budget))
            _warn($"session lease release wait timed out character={objectId} account={account} generation={fence.Generation}");
    }

    public int DrainStolenSessions(ZoneWorld world)
    {
        int kicked = 0;
        while (_stolenSessions.TryDequeue(out int objectId))
        {
            world.EndSessionForStolenLease(objectId);
            kicked++;
        }

        return kicked;
    }

    void Loop()
    {
        long refreshPeriodTicks = ToStopwatchTicks(CharacterSessionLease.RefreshPeriodMs);
        long stallAlarmTicks = ToStopwatchTicks(CharacterSessionLease.WorkerStallAlarmAfterMs);
        long nextRefresh = Stopwatch.GetTimestamp();
        while (true)
        {
            long waitUntil = nextRefresh;
            lock (_gate)
            {
                while (_running == 1 && _enter.Count == 0 && _releases.Count == 0 && Stopwatch.GetTimestamp() < waitUntil)
                {
                    int remainingMs = MillisecondsUntil(waitUntil);
                    if (remainingMs <= 0)
                        break;
                    Monitor.Wait(_gate, remainingMs);
                }

                if (_running == 0)
                    return;

                while (_enter.Count > 0)
                    ProcessEnter(_enter.Dequeue());

                while (_releases.Count > 0)
                    ProcessRelease(_releases.Dequeue());
            }

            long now = Stopwatch.GetTimestamp();
            if (now >= nextRefresh)
            {
                RefreshAllOnline();
                nextRefresh = now + refreshPeriodTicks;
                MaybeAlarmWorkerStalled(now, stallAlarmTicks);
            }
        }
    }

    void ProcessEnter(EnterWork work)
    {
        if (_store == null)
        {
            work.Completion.TrySetResult(
                new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused));
            return;
        }

        try
        {
            var result = _store.TryConfirmAccountSessionLeaseAtEnter(work.Account, work.CharacterId, work.Fence);
            work.Completion.TrySetResult(result);
        }
        catch (Exception ex)
        {
            _warn(
                $"session lease enter confirm failed character={work.CharacterId} account={work.Account}: {ex.GetType().Name}: {ex.Message}");
            work.Completion.TrySetResult(
                new AccountSessionLeaseEnterResult(AccountSessionLeaseEnterStatus.DatabaseRefused));
        }
    }

    void ProcessRelease(ReleaseWork work)
    {
        try
        {
            if (_store != null && !_store.TryReleaseAccountSessionLease(work.Account, work.ObjectId, work.Fence))
                _warn(
                    $"session lease release failed character={work.ObjectId} account={work.Account} generation={work.Fence.Generation}");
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

    void RefreshAllOnline()
    {
        if (_store == null)
            return;

        var sessions = _online.Values.ToArray();
        if (sessions.Length == 0)
        {
            Volatile.Write(ref _lastRefreshCompletedTicks, Stopwatch.GetTimestamp());
            return;
        }

        try
        {
            IReadOnlyList<int> refused = _store.RefreshAccountSessionLeasesOnline(sessions);
            foreach (int objectId in refused)
                _stolenSessions.Enqueue(objectId);
            Volatile.Write(ref _lastRefreshCompletedTicks, Stopwatch.GetTimestamp());
            Volatile.Write(ref _stallAlarmTicks, 0);
        }
        catch (Exception ex)
        {
            _warn($"session lease batch refresh failed: {ex.GetType().Name}: {ex.Message}");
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

    sealed record EnterWork(
        string Account,
        int CharacterId,
        AccountSessionFence Fence,
        TaskCompletionSource<AccountSessionLeaseEnterResult> Completion);
}