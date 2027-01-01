using Fineage.QaBots.Invariants;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorDedup
{
    public static string Key(QaInvariantFinding finding, QaWorldSnapshot snapshot) =>
        QaAnomalyCollector.DedupKey(finding, snapshot);

    public static string Key(QaSupervisorTrigger trigger, int botId, string? stepId, QaWorldSnapshot snapshot)
    {
        string cell = trigger.Code.Contains("stall", StringComparison.OrdinalIgnoreCase)
            ? $"|cell_{Quantize(snapshot.X)}_{Quantize(snapshot.Y)}"
            : "";
        return $"Supervisor|{trigger.Code}|{stepId ?? ""}{cell}|bot={botId}";
    }

    static int Quantize(int v) => v / 500;
}