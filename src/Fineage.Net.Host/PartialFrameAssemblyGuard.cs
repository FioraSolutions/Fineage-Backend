namespace Fineage.Net.Host;

/// <summary>Cancels the linked token when a partial inbound frame is not completed within the deadline.</summary>
public sealed class PartialFrameAssemblyGuard : IDisposable
{
    readonly CancellationTokenSource _fired = new();
    readonly CancellationTokenSource _linked;
    readonly TimeSpan _deadline;
    readonly TimeProvider _time;
    readonly object _sync = new();
    int _generation;
    int _armed;

    public PartialFrameAssemblyGuard(CancellationToken outer, TimeSpan deadline, TimeProvider time)
    {
        if (deadline <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(deadline));
        _deadline = deadline;
        _time = time;
        _linked = CancellationTokenSource.CreateLinkedTokenSource(outer, _fired.Token);
    }

    public CancellationToken Token => _linked.Token;

    public void NoteCompleteFrame()
    {
        lock (_sync)
        {
            _armed = 0;
            _generation++;
        }
    }

    public void NotePartialFrame()
    {
        lock (_sync)
        {
            if (_armed != 0)
                return;
            _armed = 1;
            int gen = ++_generation;
            _ = ArmAsync(gen);
        }
    }

    int _disposed;

    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed != 0)
                return;
            _disposed = 1;
            _generation++;
            _armed = 0;
        }

        _fired.Cancel();
        _fired.Dispose();
        _linked.Dispose();
    }

    async Task ArmAsync(int generation)
    {
        try
        {
            await TimeProviderAwait.Delay(_time, _deadline, _linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        lock (_sync)
        {
            if (generation == _generation && _armed != 0)
                _fired.Cancel();
        }
    }
}