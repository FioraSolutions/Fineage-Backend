namespace Fineage.Net.Tests.Testing;

/// <summary>Manual clock for pre-auth and idle deadlines without wall-clock sleeps.</summary>
public sealed class FakeTimeProvider : TimeProvider
{
    DateTimeOffset _utcNow;
    readonly List<TimerEntry> _timers = new();
    long _nextTimerId;

    public FakeTimeProvider(DateTimeOffset? start = null) =>
        _utcNow = (start ?? DateTimeOffset.UnixEpoch).ToUniversalTime();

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
        var entry = new TimerEntry(id, dueTicks, callback, state);
        _timers.Add(entry);
        return new FakeTimer(this, id);
    }

    void FireDueTimers()
    {
        var callbacks = new List<(TimerCallback Callback, object? State)>();
        for (int i = _timers.Count - 1; i >= 0; i--)
        {
            TimerEntry entry = _timers[i];
            if (entry.Canceled || entry.DueTicks > _utcNow.Ticks)
                continue;
            _timers.RemoveAt(i);
            callbacks.Add((entry.Callback, entry.State));
        }

        for (int i = callbacks.Count - 1; i >= 0; i--)
            callbacks[i].Callback(callbacks[i].State);
    }

    void CancelTimer(long id)
    {
        for (int i = 0; i < _timers.Count; i++)
        {
            if (_timers[i].Id != id)
                continue;
            TimerEntry entry = _timers[i];
            _timers[i] = entry with { Canceled = true };
            _timers.RemoveAt(i);
            return;
        }
    }

    readonly record struct TimerEntry(long Id, long DueTicks, TimerCallback Callback, object? State, bool Canceled = false);

    sealed class FakeTimer : ITimer
    {
        readonly FakeTimeProvider _owner;
        readonly long _id;
        int _disposed;

        public FakeTimer(FakeTimeProvider owner, long id)
        {
            _owner = owner;
            _id = id;
        }

        public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _disposed, 1) == 0)
                _owner.CancelTimer(_id);
        }

        public ValueTask DisposeAsync()
        {
            Dispose();
            return ValueTask.CompletedTask;
        }
    }
}