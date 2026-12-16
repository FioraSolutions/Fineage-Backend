namespace Fineage.Net.Host;

/// <summary>
/// Absolute pre-authentication deadline from connection accept until <see cref="NetConnection.MarkTransportAuthenticated"/>.
/// </summary>
public sealed class PreAuthenticationGuard : IDisposable
{
    readonly CancellationTokenSource _fired = new();
    readonly CancellationTokenSource _linked;
    readonly TimeSpan _deadline;
    readonly TimeProvider _time;
    readonly object _sync = new();
    int _generation;
    int _completed;

    public PreAuthenticationGuard(CancellationToken outer, TimeSpan deadline, TimeProvider time)
    {
        if (deadline <= TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(deadline));
        _deadline = deadline;
        _time = time;
        _linked = CancellationTokenSource.CreateLinkedTokenSource(outer, _fired.Token);
        Arm();
    }

    public CancellationToken Token => _linked.Token;

    public void Complete()
    {
        if (Interlocked.Exchange(ref _completed, 1) != 0)
            return;
        lock (_sync)
            _generation++;
        // Do not cancel _fired here: <see cref="Token"/> is linked into the live session and must
        // remain valid after transport authentication (only the absolute deadline should cancel it).
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _completed, 1) == 0)
        {
            lock (_sync)
                _generation++;
        }

        try { _fired.Cancel(); } catch (ObjectDisposedException) { }
        _fired.Dispose();
        _linked.Dispose();
    }

    void Arm()
    {
        lock (_sync)
        {
            if (_completed != 0)
                return;
            int gen = ++_generation;
            _ = ArmAsync(gen);
        }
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
            if (generation == _generation && _completed == 0)
                _fired.Cancel();
        }
    }
}