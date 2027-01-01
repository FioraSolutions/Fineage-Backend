namespace Fineage.QaBots.Supervisor;

public interface IAiSupervisor
{
    ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(QaSupervisorAnomalyRequest request, CancellationToken ct);
}