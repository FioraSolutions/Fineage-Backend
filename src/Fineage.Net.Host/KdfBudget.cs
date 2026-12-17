namespace Fineage.Net.Host;

public sealed class KdfBudgetSettings
{
    public KdfBudgetSettings(int maxConcurrent, int maxQueueDepth)
    {
        if (maxConcurrent < 1)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrent));
        if (maxQueueDepth < 0)
            throw new ArgumentOutOfRangeException(nameof(maxQueueDepth));
        MaxConcurrent = maxConcurrent;
        MaxQueueDepth = maxQueueDepth;
    }

    public static KdfBudgetSettings Standard { get; } = new(maxConcurrent: 32, maxQueueDepth: 64);

    public int MaxConcurrent { get; }
    public int MaxQueueDepth { get; }
}

/// <summary>Bounds concurrent password KDF work; extra attempts are rejected without entering KDF.</summary>
public sealed class KdfBudget : IDisposable
{
    readonly KdfBudgetSettings _settings;
    readonly SemaphoreSlim _slots;
    readonly object _sync = new();
    int _active;
    int _reserved;
    int _disposed;

    public KdfBudget(KdfBudgetSettings settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _slots = new SemaphoreSlim(settings.MaxConcurrent, settings.MaxConcurrent);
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

        lock (_sync)
        {
            if (_active + _reserved >= _settings.MaxConcurrent + _settings.MaxQueueDepth)
            {
                lease = null;
                return false;
            }

            _reserved++;
        }

        if (!_slots.Wait(0))
        {
            lock (_sync)
                _reserved--;
            lease = null;
            return false;
        }

        lock (_sync)
        {
            _reserved--;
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
            _active--;
        _slots.Release();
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