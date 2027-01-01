using Fineage.QaBots.Reporting;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Supervisor;

public sealed class QaSupervisorAnomalyRequest
{
    public int SchemaVersion { get; init; } = 1;
    public string Kind { get; init; } = "anomaly";
    public required string RunId { get; init; }
    public required string Commit { get; init; }
    public required string Scenario { get; init; }
    public required int Seed { get; init; }
    public required int BotId { get; init; }
    public required QaSupervisorTrigger Trigger { get; init; }
    public string? StepId { get; init; }
    public string? Behavior { get; init; }
    public required QaSupervisorSnapshot Snapshot { get; init; }
    public required IReadOnlyList<QaHighSignalEntry> HighSignalEvents { get; init; }
    public required IReadOnlyList<QaTraceEntry> ProtocolTrace { get; init; }
    public QaSupervisorOracleContext? Oracle { get; init; }
}

public sealed record QaSupervisorTrigger(string Code, string Detail, DateTimeOffset At);

public sealed record QaSupervisorSnapshot(
    int Level,
    int ClassId,
    int X,
    int Y,
    int Z,
    int CurHp,
    int MaxHp,
    int CurMp,
    int MaxMp,
    long Adena,
    bool InParty,
    int? ClanId,
    int DeathsSession,
    int KillsSession);

public sealed record QaSupervisorOracleContext(string AssertBehavior, string ExpectedSummary, string ObservedSummary);

public sealed class QaSupervisorResponse
{
    public int SchemaVersion { get; init; } = 1;
    public required string Classification { get; init; }
    public required string Summary { get; init; }
    public IReadOnlyList<string> ReproHints { get; init; } = [];
    /// <summary><c>http</c>, <c>offline</c>, or <c>offline_fallback</c>.</summary>
    public required string Source { get; init; }
}

public sealed class QaSupervisorReproDocument
{
    public int SchemaVersion { get; init; } = 1;
    public required string DedupKey { get; init; }
    public required string Classification { get; init; }
    public required string Summary { get; init; }
    public required QaSupervisorAnomalyRequest Request { get; init; }
    public required QaSupervisorResponse Response { get; init; }
    public required IReadOnlyList<QaHighSignalEntry> HighSignalEvents { get; init; }
    public required IReadOnlyList<QaTraceEntry> ProtocolTrace { get; init; }
}