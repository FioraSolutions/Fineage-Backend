namespace Fineage.QaBots.Tests.Supervisor;

/// <summary>Manual clock so <see cref="Task.Delay(TimeSpan, TimeProvider, CancellationToken)"/> does not sleep on the wall clock.</summary>
public sealed class FakeTimeProvider : TimeProvider
{
    DateTimeOffset _utcNow;
    readonly List<TimerEntry> _timers = [];
    readonly object _timerSync = new();
    long _nextTimerId;

    public FakeTimeProvider(DateTimeOffset? start = null) =>
        _utcNow = (start ?? DateTimeOffset.UtcNow).ToUniversalTime();

    public void Advance(TimeSpan delta) => AdvanceTo(_utcNow.Add(delta));

    public void AdvanceTo(DateTimeOffset utcNow)
    {
        _utcNow = utcNow.ToUniversalTime();
        FireDueTimers();
    }

    public override DateTimeOffset GetUtcNow() => _utcNow;

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
    {
        if (period != Timeout.InfiniteTimeSpan)
            throw new NotSupportedException("FakeTimeProvider supports one-shot timers only.");
        long dueTicks = dueTime <= TimeSpan.Zero ? _utcNow.Ticks : _utcNow.Add(dueTime).Ticks;
        long id = Interlocked.Increment(ref _nextTimerId);
        lock (_timerSync)
            _timers.Add(new TimerEntry(id, dueTicks, callback, state));
        return new FakeTimer(this, id);
    }

    void FireDueTimers()
    {
        while (true)
        {
            TimerEntry due;
            lock (_timerSync)
            {
                int dueIndex = -1;
                for (int i = 0; i < _timers.Count; i++)
                {
                    TimerEntry entry = _timers[i];
                    if (!entry.Canceled && entry.DueTicks <= _utcNow.Ticks)
                    {
                        dueIndex = i;
                        break;
                    }
                }

                if (dueIndex < 0)
                    return;

                due = _timers[dueIndex];
                _timers.RemoveAt(dueIndex);
            }

            due.Callback(due.State);
        }
    }

    void CancelTimer(long id)
    {
        lock (_timerSync)
        {
            for (int i = 0; i < _timers.Count; i++)
            {
                if (_timers[i].Id != id)
                    continue;
                _timers.RemoveAt(i);
                return;
            }
        }
    }

    readonly record struct TimerEntry(long Id, long DueTicks, TimerCallback Callback, object? State, bool Canceled = false);

    sealed class FakeTimer(FakeTimeProvider owner, long id) : ITimer
    {
        int _disposed;

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                owner.CancelTimer(id);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}