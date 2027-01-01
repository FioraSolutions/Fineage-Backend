namespace Fineage.QaBots.Panel;

/// <summary>Hourly rolling budget for HTTP supervisor calls and token usage.</summary>
public sealed class QaPanelHourlyBudget
{
    readonly object _gate = new();
    DateTimeOffset _windowStart = DateTimeOffset.UtcNow;
    int _calls;
    long _tokens;

    public int CallsInWindow
    {
        get
        {
            lock (_gate)
            {
                RollWindowIfNeeded();
                return _calls;
            }
        }
    }

    public long TokensInWindow
    {
        get
        {
            lock (_gate)
            {
                RollWindowIfNeeded();
                return _tokens;
            }
        }
    }

    public bool TryAcquireCall(int maxCallsPerHour, long maxTokensPerHour, int estimatedTokens, out string? reason)
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
            if (_calls >= maxCallsPerHour)
            {
                reason = "hourly supervisor call cap reached";
                return false;
            }

            if (maxTokensPerHour > 0 && _tokens + estimatedTokens > maxTokensPerHour)
            {
                reason = "hourly token budget cap reached";
                return false;
            }

            _calls++;
            if (estimatedTokens > 0)
                _tokens += estimatedTokens;
            reason = null;
            return true;
        }
    }

    public void RecordActualTokens(int promptTokens, int completionTokens)
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
            long delta = promptTokens + completionTokens;
            if (delta > 0)
                _tokens += delta;
        }
    }

    void RollWindowIfNeeded()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (now - _windowStart < TimeSpan.FromHours(1))
            return;

        _windowStart = now;
        _calls = 0;
        _tokens = 0;
    }
}