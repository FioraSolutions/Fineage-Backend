using System.Collections.Generic;

namespace Fineage.Net.Host;

/// <summary>
/// Thread-safe occupancy counter per string key with a bounded key store and TTL eviction.
/// Shared by TCP connection admission (SEC-5) and login throttling (SEC-6).
/// </summary>
public sealed class BoundedKeyedLimiter
{
    readonly int _capacity;
    readonly long _entryTtlTicks;
    readonly TimeProvider _time;
    readonly object _sync = new();
    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public BoundedKeyedLimiter(int capacity, TimeSpan entryTimeToLive, TimeProvider time)
    {
        if (capacity < 1)
            throw new ArgumentOutOfRangeException(nameof(capacity));
        if (entryTimeToLive <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(entryTimeToLive));
        _capacity = capacity;
        _entryTtlTicks = entryTimeToLive.Ticks;
        _time = time;
    }

    /// <summary>How many keys are currently materialized (including zero occupancy).</summary>
    public int KeyCount
    {
        get
        {
            lock (_sync)
                return _entries.Count;
        }
    }

    /// <summary>
    /// Increments occupancy for <paramref name="key"/> when it is strictly below <paramref name="limit"/>.
    /// Returns a lease that must be disposed to release the slot.
    /// </summary>
    public BoundedKeyedLimiterLease? TryAcquire(string key, int limit)
    {
        if (string.IsNullOrEmpty(key))
            throw new ArgumentException("bounded_keyed_limiter_empty_key", nameof(key));
        if (limit < 1)
            throw new ArgumentOutOfRangeException(nameof(limit));

        lock (_sync)
        {
            long now = _time.GetUtcNow().Ticks;
            EvictExpiredLocked(now);
            if (!_entries.TryGetValue(key, out Entry? entry))
            {
                if (!TryMakeRoomForNewKeyLocked(now))
                    return null;
                entry = new Entry(now);
                _entries[key] = entry;
            }

            if (entry.Occupancy >= limit)
                return null;

            entry.Occupancy++;
            entry.LastTouchTicks = now;
            return new BoundedKeyedLimiterLease(this, key);
        }
    }

    internal void Release(string key)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue(key, out Entry? entry))
                throw new InvalidOperationException($"bounded_keyed_limiter_release_unknown_key: key={key}");

            if (entry.Occupancy <= 0)
                throw new InvalidOperationException($"bounded_keyed_limiter_release_underflow: key={key}");

            entry.Occupancy--;
            entry.LastTouchTicks = _time.GetUtcNow().Ticks;
            if (entry.Occupancy == 0)
                _entries.Remove(key);
        }
    }

    bool TryMakeRoomForNewKeyLocked(long nowTicks)
    {
        if (_entries.Count < _capacity)
            return true;

        string? oldestKey = null;
        long oldestTouch = long.MaxValue;
        foreach (KeyValuePair<string, Entry> pair in _entries)
        {
            if (pair.Value.Occupancy != 0)
                continue;
            if (pair.Value.LastTouchTicks < oldestTouch)
            {
                oldestTouch = pair.Value.LastTouchTicks;
                oldestKey = pair.Key;
            }
        }

        if (oldestKey == null)
            return false;

        _entries.Remove(oldestKey);
        return _entries.Count < _capacity;
    }

    void EvictExpiredLocked(long nowTicks)
    {
        if (_entries.Count == 0)
            return;

        List<string>? expired = null;
        foreach (KeyValuePair<string, Entry> pair in _entries)
        {
            if (pair.Value.Occupancy != 0)
                continue;
            if (nowTicks - pair.Value.LastTouchTicks >= _entryTtlTicks)
                (expired ??= new List<string>()).Add(pair.Key);
        }

        if (expired == null)
            return;

        for (int i = 0; i < expired.Count; i++)
            _entries.Remove(expired[i]);
    }

    sealed class Entry(long lastTouchTicks)
    {
        public int Occupancy;
        public long LastTouchTicks = lastTouchTicks;
    }
}

/// <summary>Releases one <see cref="BoundedKeyedLimiter.TryAcquire"/> slot.</summary>
public sealed class BoundedKeyedLimiterLease : IDisposable
{
    readonly BoundedKeyedLimiter _owner;
    readonly string _key;
    int _released;

    internal BoundedKeyedLimiterLease(BoundedKeyedLimiter owner, string key)
    {
        _owner = owner;
        _key = key;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _released, 1) != 0)
            return;
        _owner.Release(_key);
    }
}