using Fineage.QaBots.Supervisor;

namespace Fineage.QaBots;

public sealed class QaRunOptions
{
    public string? LoginLogPath { get; init; }
    public string? ZoneLogPath { get; init; }
    public int? ZonePid { get; init; }
    public bool RequirePerfGates { get; init; }
    public string? ReportDir { get; init; }
    public TimeProvider? TimeProvider { get; init; }

    /// <summary>When set, overrides <see cref="QaSupervisorRunBootstrap"/> (tests only).</summary>
    public QaSupervisorHost? SupervisorHost { get; init; }
}