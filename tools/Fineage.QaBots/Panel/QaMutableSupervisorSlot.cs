using Fineage.QaBots.Supervisor;

namespace Fineage.QaBots.Panel;

/// <summary>Hot-swappable <see cref="IAiSupervisor"/> delegate for the panel orchestrator.</summary>
public sealed class QaMutableSupervisorSlot : IAiSupervisor, IDisposable
{
    IAiSupervisor _current = new NoOpSupervisor();
    readonly object _gate = new();
    IDisposable? _owned;

    public void Replace(IAiSupervisor supervisor, IDisposable? ownedDisposable = null)
    {
        ArgumentNullException.ThrowIfNull(supervisor);
        lock (_gate)
        {
            _owned?.Dispose();
            _owned = ownedDisposable;
            _current = supervisor;
        }
    }

    public ValueTask<QaSupervisorResponse> EvaluateAnomalyAsync(
        QaSupervisorAnomalyRequest request,
        CancellationToken ct)
    {
        IAiSupervisor current;
        lock (_gate)
            current = _current;
        return current.EvaluateAnomalyAsync(request, ct);
    }

    public void Dispose()
    {
        lock (_gate)
            _owned?.Dispose();
    }
}