using Fineage.QaBots.Director;

namespace Fineage.QaBots.Panel;

public sealed class QaPanelDirectorBudget : IQaDirectorBudget
{
    readonly object _gate = new();
    readonly QaPanelHourlyBudget _hourly;
    readonly QaPanelDailyBudget _daily;

    public QaPanelDirectorBudget(QaPanelHourlyBudget hourly, QaPanelDailyBudget daily)
    {
        _hourly = hourly;
        _daily = daily;
    }

    public QaPanelHourlyBudget Hourly => _hourly;
    public QaPanelDailyBudget Daily => _daily;

    public bool TryBeginCall(
        int maxCallsPerHour,
        long maxTokensPerHour,
        int maxCallsPerDay,
        long maxTokensPerDay,
        int estimatedTokens,
        out string? reason)
    {
        lock (_gate)
        {
            if (!_hourly.CanAcquireCall(maxCallsPerHour, maxTokensPerHour, estimatedTokens, out reason))
                return false;

            if (!_daily.CanAcquireCall(maxCallsPerDay, maxTokensPerDay, estimatedTokens, out reason))
                return false;

            _hourly.CommitCall();
            _daily.CommitCall();
            reason = null;
            return true;
        }
    }

    public void CompleteSuccessfulCall(int promptTokens, int completionTokens)
    {
        lock (_gate)
        {
            _hourly.FinalizeSuccessfulCall(promptTokens, completionTokens);
            _daily.FinalizeSuccessfulCall(promptTokens, completionTokens);
        }
    }

    public void AddTokenUsage(int promptTokens, int completionTokens)
    {
        lock (_gate)
        {
            long delta = Math.Max(0, promptTokens) + Math.Max(0, completionTokens);
            if (delta <= 0)
                return;

            _hourly.AddTokens(delta);
            _daily.AddTokens(delta);
        }
    }

    public void AbortCall()
    {
        lock (_gate)
        {
            _hourly.RollbackPendingCall();
            _daily.RollbackPendingCall();
        }
    }

    public void AcknowledgeHttpCall()
    {
        lock (_gate)
        {
            _hourly.FinalizeSuccessfulCall(0, 0);
            _daily.FinalizeSuccessfulCall(0, 0);
        }
    }
}