namespace Fineage.QaBots.Panel;

public enum QaBotWorkerStatus
{
    Stopped,
    Running,
    Reconnecting,
    Error
}

public sealed record QaBotLogLine(DateTimeOffset At, string Level, string Message);

public sealed record QaBotAnomalyLine(DateTimeOffset At, string Code, string Summary);

public sealed class QaBotLiveSnapshot
{
    public int BotId { get; init; }
    public QaBotWorkerStatus Status { get; set; } = QaBotWorkerStatus.Stopped;
    public string Account { get; set; } = "";
    public string CharacterName { get; set; } = "";
    public int Level { get; set; }
    public int ClassId { get; set; }
    public string ZoneRegion { get; set; } = "";
    public int X { get; set; }
    public int Y { get; set; }
    public int Z { get; set; }
    public string CurrentGoal { get; set; } = "";
    public string CurrentAction { get; set; } = "";
    public string? CurrentQuestId { get; set; }
    public int Kills { get; set; }
    public int Deaths { get; set; }
    public long Adena { get; set; }
    public int AnomalyCount { get; set; }
    public int RestartCount { get; set; }
    public string? LastError { get; set; }
    public DateTimeOffset? LastUpdatedAt { get; set; }
    public QaRingBuffer<QaBotLogLine> Logs { get; } = new(80);
    public QaRingBuffer<QaBotAnomalyLine> Anomalies { get; } = new(40);
}

public sealed record QaPanelSummary(
    int OnlineBots,
    int TotalKills,
    int TotalAnomalies,
    int TotalDeaths,
    string SupervisorMode,
    int SupervisorCallsThisHour,
    long SupervisorTokensThisHour,
    string DirectorMode,
    int DirectorCallsThisHour,
    long DirectorTokensThisHour,
    int DirectorCallsToday,
    long DirectorTokensToday,
    bool EmergencyStopEngaged);