namespace Fineage.QaBots.Supervisor;

public interface IQaSupervisorReproWriter
{
    Task<string?> TryWriteAsync(QaSupervisorReproDocument document, CancellationToken cancellationToken);
}