using Fineage.QaBots.Director;

namespace Fineage.QaBots.Panel;

public sealed class QaPanelDirectorBudget : IQaDirectorBudget
{
    readonly QaPanelHourlyBudget _hourly;
    readonly QaPanelDailyBudget _daily;

    public QaPanelDirectorBudget(QaPanelHourlyBudget hourly, QaPanelDailyBudget daily)
    {
        _hourly = hourly;
        _daily = daily;
    }

    public QaPanelHourlyBudget Hourly => _hourly;
    public QaPanelDailyBudget Daily => _daily;

    public bool TryAcquireCall(
        int maxCallsPerHour,
        long maxTokensPerHour,
        int maxCallsPerDay,
        long maxTokensPerDay,
        int estimatedTokens,
        out string? reason)
    {
        if (!_hourly.TryAcquireCall(maxCallsPerHour, maxTokensPerHour, estimatedTokens, out reason))
            return false;

        if (!_daily.TryAcquireCall(maxCallsPerDay, maxTokensPerDay, estimatedTokens, out reason))
            return false;

        return true;
    }

    public void RecordActualTokens(int promptTokens, int completionTokens)
    {
        _hourly.RecordActualTokens(promptTokens, completionTokens);
        _daily.RecordActualTokens(promptTokens, completionTokens);
    }
}