namespace Fineage.QaBots;

public sealed class QaRunOptions
{
    public string? LoginLogPath { get; init; }
    public string? ZoneLogPath { get; init; }
    public int? ZonePid { get; init; }
    public bool RequirePerfGates { get; init; }
}