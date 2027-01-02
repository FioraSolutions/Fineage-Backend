namespace Fineage.QaBots.Panel;

/// <summary>Hourly rolling budget for HTTP supervisor calls and token usage.</summary>
public sealed class QaPanelHourlyBudget
{
    readonly object _gate = new();
    DateTimeOffset _windowStart = DateTimeOffset.UtcNow;
    int _calls;
    long _tokens;
    int _pendingCallSlots;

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
            if (maxCallsPerHour <= 0)
            {
                reason = "hourly director call cap is not configured";
                return false;
            }

            if (_calls + _pendingCallSlots >= maxCallsPerHour)
            {
                reason = "hourly director call cap reached";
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

    public bool CanAcquireCall(int maxCallsPerHour, long maxTokensPerHour, int estimatedTokens, out string? reason)
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
            if (maxCallsPerHour <= 0)
            {
                reason = "hourly director call cap is not configured";
                return false;
            }

            if (_calls + _pendingCallSlots >= maxCallsPerHour)
            {
                reason = "hourly director call cap reached";
                return false;
            }

            if (maxTokensPerHour > 0 && _tokens + estimatedTokens > maxTokensPerHour)
            {
                reason = "hourly token budget cap reached";
                return false;
            }

            reason = null;
            return true;
        }
    }

    public void CommitCall()
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
            _pendingCallSlots++;
        }
    }

    public void FinalizeSuccessfulCall(int promptTokens, int completionTokens)
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
            if (_pendingCallSlots > 0)
                _pendingCallSlots--;
            _calls++;
            long actual = Math.Max(0, promptTokens) + Math.Max(0, completionTokens);
            if (actual > 0)
                _tokens += actual;
        }
    }

    public void RollbackPendingCall()
    {
        lock (_gate)
        {
            if (_pendingCallSlots > 0)
                _pendingCallSlots--;
        }
    }

    public void AddTokens(long delta)
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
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
        _pendingCallSlots = 0;
    }
}