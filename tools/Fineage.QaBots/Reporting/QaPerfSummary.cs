using Fineage.LoadTest.Reporting;

namespace Fineage.QaBots.Reporting;

public sealed class QaPerfSummary
{
    public required string GateScenarioName { get; init; }
    public int SoakDurationSeconds { get; init; }
    public int MetricsSamples { get; init; }
    public double TickP50Ms { get; init; }
    public double TickP95Ms { get; init; }
    public double TickP99Ms { get; init; }
    public double TickMaxMs { get; init; }
    public double CommandToMailboxesP99Ms { get; init; }
    public int PeakZoneOnline { get; init; }
    public int DisconnectCount { get; init; }
    public bool GatesPassed { get; init; }
    public IReadOnlyList<GateVerdict> GateVerdicts { get; init; } = [];
    /// <summary>
    /// When perf gates fail, true if symptoms match open perf regression
    /// <see href="https://github.com/FioraSolutions/Fineage-Backend/issues/1576">#1576</see>.
    /// </summary>
    public bool PerfFailureMayBeIssue1576 { get; init; }
    public string? Issue1576Note { get; init; }
}

public sealed class QaZoneBaselineCheck
{
    public required QaZoneWorkloadGauges PreSoak { get; init; }
    public required QaZoneWorkloadGauges PostLogout { get; init; }
    public long? ZoneRssBytesPre { get; init; }
    public long? ZoneRssBytesPost { get; init; }
    public bool Passed { get; init; }
    public string? FailureDetail { get; init; }
}

/// <summary>
/// Prometheus workload proxies for zone occupancy (no per-entity gauge without server export).
/// </summary>
public sealed class QaZoneWorkloadGauges
{
    public int ZoneOnline { get; init; }
    public long ZoneConnections { get; init; }
    public long CommandIngressQueued { get; init; }
    public long PersistPending { get; init; }
}

public sealed class QaRunnerHealthSummary
{
    public double MaxSchedulerLagMs { get; init; }
    public long RunnerRssBytesMax { get; init; }
    public int HostPauseCount { get; init; }
    public bool Passed { get; init; }
    public string? FailureDetail { get; init; }
}