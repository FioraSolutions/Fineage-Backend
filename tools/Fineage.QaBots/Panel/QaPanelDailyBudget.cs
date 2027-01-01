namespace Fineage.QaBots.Panel;

/// <summary>Rolling 24h budget for QA director HTTP calls and tokens.</summary>
public sealed class QaPanelDailyBudget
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

    public bool CanAcquireCall(int maxCallsPerDay, long maxTokensPerDay, int estimatedTokens, out string? reason)
    {
        lock (_gate)
        {
            RollWindowIfNeeded();
            if (maxCallsPerDay <= 0)
            {
                reason = "daily director call cap is not configured";
                return false;
            }

            if (_calls + _pendingCallSlots >= maxCallsPerDay)
            {
                reason = "daily director call cap reached";
                return false;
            }

            if (maxTokensPerDay > 0 && _tokens + estimatedTokens > maxTokensPerDay)
            {
                reason = "daily director token budget cap reached";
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

    public void SetActualTokens(int promptTokens, int completionTokens)
    {
        FinalizeSuccessfulCall(promptTokens, completionTokens);
    }

    void RollWindowIfNeeded()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        if (now - _windowStart < TimeSpan.FromDays(1))
            return;

        _windowStart = now;
        _calls = 0;
        _tokens = 0;
        _pendingCallSlots = 0;
    }
}