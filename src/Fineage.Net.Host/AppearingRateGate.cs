namespace Fineage.Net.Host;

/// <summary>
/// Per-connection <see cref="Fineage.Net.Contract.NetOpcode.Appearing"/> cap (retail post-teleport resync).
/// Excess requests are dropped silently (no reject, no session close).
/// </summary>
public sealed class AppearingRateGate
{
    public const int DefaultMaxPerWindow = 5;
    public const int DefaultWindowMs = 10_000;

    readonly int _maxPerWindow;
    readonly int _windowMs;
    readonly Func<int> _tickMs;
    int _windowStart;
    int _count;

    public AppearingRateGate(
        int maxPerWindow = DefaultMaxPerWindow,
        int windowMs = DefaultWindowMs,
        Func<int>? tickMs = null)
    {
        _maxPerWindow = Math.Max(1, maxPerWindow);
        _windowMs = Math.Max(1000, windowMs);
        _tickMs = tickMs ?? (static () => Environment.TickCount);
        _windowStart = _tickMs();
    }

    public bool TryConsume()
    {
        int now = _tickMs();
        if (unchecked(now - _windowStart) >= _windowMs)
        {
            _windowStart = now;
            _count = 0;
        }

        if (_count >= _maxPerWindow)
            return false;

        _count++;
        return true;
    }
}