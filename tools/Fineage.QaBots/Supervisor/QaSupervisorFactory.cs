namespace Fineage.QaBots.Supervisor;

public enum QaSupervisorMode
{
    Disabled,
    Noop,
    Offline,
    Record,
}

public static class QaSupervisorFactory
{
    public static QaSupervisorMode ParseMode(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return QaSupervisorMode.Offline;
        return raw.Trim().ToLowerInvariant() switch
        {
            "disabled" => QaSupervisorMode.Disabled,
            "noop" => QaSupervisorMode.Noop,
            "offline" => QaSupervisorMode.Offline,
            "record" => QaSupervisorMode.Record,
            "http" => throw new InvalidOperationException(
                "FINEAGE_QA_SUPERVISOR=http is not implemented yet; anomaly HTTP supervisors must not send life reviews (those stay offline)."),
            _ => throw new InvalidOperationException(
                $"unknown FINEAGE_QA_SUPERVISOR mode '{raw}'. Allowed: disabled, noop, offline, record.")
        };
    }

    public static QaSupervisorMode ParseModeFromEnvironment() =>
        ParseMode(Environment.GetEnvironmentVariable("FINEAGE_QA_SUPERVISOR"));

    public static IAiSupervisor Create(QaSupervisorMode mode, string? recordingDir)
    {
        return mode switch
        {
            QaSupervisorMode.Disabled or QaSupervisorMode.Noop => new NoOpSupervisor(),
            QaSupervisorMode.Offline => new OfflineHeuristicSupervisor(),
            QaSupervisorMode.Record => new RecordingAiSupervisor(
                new OfflineHeuristicSupervisor(),
                recordingDir ?? throw new InvalidOperationException(
                    "FINEAGE_QA_SUPERVISOR=record requires a supervisor report directory (passed via run options).")),
            _ => throw new InvalidOperationException($"supervisor mode {mode} is not supported.")
        };
    }
}