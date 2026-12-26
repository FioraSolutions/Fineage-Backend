namespace Fineage.Net.Host;

/// <summary>
/// Per-connection Ping keepalive cap. Excess Pings are dropped silently (no reject, no session close).
/// Separate from <see cref="MessageRateGate"/> so burst Pings after a stall do not trip game-command limits.
/// </summary>
public sealed class PingRateGate
{
    public const int DefaultMaxPerSecond = 5;

    readonly int _maxPerSecond;
    readonly Func<int> _tickMs;
    int _windowStart;
    int _count;

    public PingRateGate(int maxPerSecond = DefaultMaxPerSecond, Func<int>? tickMs = null)
    {
        _maxPerSecond = Math.Max(1, maxPerSecond);
        _tickMs = tickMs ?? (static () => Environment.TickCount);
        _windowStart = _tickMs();
    }

    public bool TryConsume()
    {
        int now = _tickMs();
        if (unchecked(now - _windowStart) >= 1000)
        {
            _windowStart = now;
            _count = 0;
        }

        if (_count >= _maxPerSecond)
            return false;

        _count++;
        return true;
    }
}