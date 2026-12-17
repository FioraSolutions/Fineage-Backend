namespace Fineage.Net.Host;

public sealed class KdfBudgetSettings
{
    public KdfBudgetSettings(int maxInFlight)
    {
        if (maxInFlight < 1)
            throw new ArgumentOutOfRangeException(nameof(maxInFlight));
        MaxInFlight = maxInFlight;
    }

    public static KdfBudgetSettings Standard { get; } = new(maxInFlight: 32);

    /// <summary>Maximum concurrent password KDF operations (no queued wait; excess attempts are rejected).</summary>
    public int MaxInFlight { get; }
}

/// <summary>Bounds concurrent password KDF work; extra attempts are rejected without entering KDF.</summary>
public sealed class KdfBudget : IDisposable
{
    readonly SemaphoreSlim _slots;
    readonly object _sync = new();
    int _active;
    int _disposed;

    public KdfBudget(KdfBudgetSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _slots = new SemaphoreSlim(settings.MaxInFlight, settings.MaxInFlight);
    }

    public int PeakConcurrency { get; private set; }

    public int ActiveCount
    {
        get
        {
            lock (_sync)
                return _active;
        }
    }

    public bool TryAcquire(out KdfBudgetLease? lease)
    {
        ObjectDisposedException.ThrowIf(_disposed != 0, this);

        if (!_slots.Wait(0))
        {
            lease = null;
            return false;
        }

        lock (_sync)
        {
            _active++;
            if (_active > PeakConcurrency)
                PeakConcurrency = _active;
        }

        lease = new KdfBudgetLease(this);
        return true;
    }

    void Release()
    {
        lock (_sync)
        {
            if (_active > 0)
                _active--;
            if (_disposed != 0)
                return;
        }

        try
        {
            _slots.Release();
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
            return;
        _slots.Dispose();
    }

    public sealed class KdfBudgetLease : IDisposable
    {
        readonly KdfBudget _owner;
        int _released;

        internal KdfBudgetLease(KdfBudget owner) => _owner = owner;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) != 0)
                return;
            _owner.Release();
        }
    }
}