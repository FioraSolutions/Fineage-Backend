using Fineage.QaBots.Invariants;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Reporting;

public sealed class QaAnomaly
{
    public required string DedupKey { get; init; }
    public required string Invariant { get; init; }
    public required string ErrorCode { get; init; }
    public required string Summary { get; init; }
    public int BotId { get; init; }
    public string? StepId { get; init; }
    public string? QuestId { get; init; }
    public int RepeatCount { get; set; } = 1;
    public IReadOnlyList<QaTraceEntry> Trace { get; init; } = [];
}

public sealed class QaAnomalyCollector
{
    readonly Dictionary<string, QaAnomaly> _byKey = new(StringComparer.Ordinal);

    public IReadOnlyList<QaAnomaly> Anomalies => _byKey.Values.OrderBy(a => a.DedupKey).ToList();

    public void Add(QaInvariantFinding finding, QaTraceRingBuffer trace, QaWorldSnapshot snapshot)
    {
        string key = DedupKey(finding, snapshot);
        if (_byKey.TryGetValue(key, out var existing))
        {
            existing.RepeatCount++;
            return;
        }

        _byKey[key] = new QaAnomaly
        {
            DedupKey = key,
            Invariant = finding.Invariant,
            ErrorCode = finding.ErrorCode,
            Summary = finding.Summary,
            BotId = finding.BotId,
            StepId = finding.StepId,
            QuestId = finding.QuestId,
            Trace = trace.Snapshot(finding.At)
        };
    }

    public static string DedupKey(QaInvariantFinding finding, QaWorldSnapshot snapshot)
    {
        string cell = finding.Stuck
            ? $"|cell_{Quantize(snapshot.X)}_{Quantize(snapshot.Y)}"
            : "";
        return $"{finding.Invariant}|{finding.ErrorCode}|{finding.QuestId ?? ""}|{finding.StepId ?? ""}{cell}";
    }

    static int Quantize(int v) => v / 500;
}