using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots.Reporting;

public sealed class QaReport
{
    public int SchemaVersion { get; init; } = 3;
    public required string Scenario { get; init; }
    public int Seed { get; init; }
    public required string RunId { get; init; }
    public required string Commit { get; init; }
    public DateTimeOffset StartedAt { get; init; }
    public DateTimeOffset EndedAt { get; init; }
    public required IReadOnlyList<string> BotAccounts { get; init; }
    public bool Passed { get; init; }
    public string? FailureSummary { get; init; }
    public IReadOnlyList<QaAnomaly> Anomalies { get; init; } = [];
    public required QaInvariantSummary InvariantSummary { get; init; }
    public QaPerfSummary? Perf { get; init; }
    public QaZoneBaselineCheck? ZoneBaseline { get; init; }
    public QaRunnerHealthSummary? RunnerHealth { get; init; }
    public QaSupervisorRunSummary? Supervisor { get; init; }
    public QaLifeReviewRunSummary? LifeReview { get; init; }
}

public sealed record QaInvariantSummary(int Checked, int Failed);

public sealed record QaSupervisorRunSummary(
    int DistinctFindings,
    int MergedDuplicates,
    int UnfinishedEvaluations,
    int SuppressedExternalCalls,
    int CanceledInFlightCalls,
    int ExternalCallsStarted,
    int ExternalCallsCompleted);