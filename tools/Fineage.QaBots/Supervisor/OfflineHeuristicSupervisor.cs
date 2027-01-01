namespace Fineage.QaBots.Supervisor;

/// <summary>Deterministic classification for CI and local runs (no network).</summary>
public sealed class OfflineHeuristicSupervisor : IAiSupervisor
{
    public ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(QaSupervisorAnomalyRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        bool oracle = request.Trigger.Code == "oracle_mismatch" || request.Oracle is not null;
        string classification = oracle ? "server_bug" : "inconclusive";
        string summary = oracle
            ? "aCis oracle mismatch — treat as probable server/datapack bug."
            : $"Supervisor offline heuristic: {request.Trigger.Code} — inconclusive without LLM.";
        return ValueTask.FromResult(new QaSupervisorResponse
        {
            Classification = classification,
            Summary = summary,
            Source = "offline",
            ReproHints =
            [
                $"scenario={request.Scenario}",
                $"seed={request.Seed}",
                $"step={request.StepId ?? ""}",
                $"trigger={request.Trigger.Code}"
            ]
        });
    }
}