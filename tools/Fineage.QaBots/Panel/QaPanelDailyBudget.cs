namespace Fineage.QaBots.Panel;

/// <summary>Rolling 24h budget for QA director HTTP calls and tokens.</summary>
public sealed class QaPanelDailyBudget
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

    public bool TryAcquireCall(int maxCallsPerDay, long maxTokensPerDay, int estimatedTokens, out string? reason)
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
            if (maxCallsPerDay > 0 && _calls >= maxCallsPerDay)
            {
                reason = "daily director call cap reached";
                return false;
            }

            if (maxTokensPerDay > 0 && _tokens + estimatedTokens > maxTokensPerDay)
            {
                reason = "daily director token budget cap reached";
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
        if (now - _windowStart < TimeSpan.FromDays(1))
            return;

        _windowStart = now;
        _calls = 0;
        _tokens = 0;
    }
}