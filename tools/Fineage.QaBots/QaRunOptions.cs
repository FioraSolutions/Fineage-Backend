using Fineage.QaBots.Supervisor;
using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots;

public sealed class QaRunOptions
{
    public string? LoginLogPath { get; init; }
    public string? ZoneLogPath { get; init; }
    public int? ZonePid { get; init; }
    public bool RequirePerfGates { get; init; }
    public string? ReportDir { get; init; }
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>When set, overrides <see cref="QaSupervisorRunBootstrap"/> supervisor host (tests only).</summary>
    public QaSupervisorHost? SupervisorHost { get; init; }

    /// <summary>When set, overrides life-review host creation (tests only).</summary>
    public QaLifeReviewHost? LifeReviewHost { get; init; }

    /// <summary>Per-bot life review window; when unset, parsed from environment at runner start.</summary>
    public QaLifeReviewInterval? LifeReviewInterval { get; init; }
}