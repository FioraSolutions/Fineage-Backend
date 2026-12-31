namespace Fineage.QaBots.Supervisor;

public sealed class NoOpSupervisor : IAiSupervisor
{
    public ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(QaSupervisorAnomalyRequest request, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(new QaSupervisorResponse
        {
            Classification = "inconclusive",
            Summary = "supervisor disabled (noop)",
            Source = "offline"
        });
    }
}