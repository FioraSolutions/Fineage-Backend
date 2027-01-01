using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots.Supervisor;

public sealed record QaSupervisorRunHosts(QaSupervisorHost? Supervisor, QaLifeReviewHost? LifeReview);

public static class QaSupervisorRunBootstrap
{
    public static QaSupervisorRunHosts CreateHosts(string reportDir, QaLifeReviewInterval lifeReviewInterval)
    {
        var mode = QaSupervisorFactory.ParseModeFromEnvironment();
        string recordingDir = Path.Combine(reportDir, "supervisor-recordings");
        string reproDir = Path.Combine(reportDir, "supervisor-repro");
        var rateLimiter = new QaSupervisorRateLimiter();
        var supervisor = QaSupervisorFactory.Create(
            mode,
            mode == QaSupervisorMode.Record ? recordingDir : null,
            rateLimiter);
        IQaSupervisorReproWriter? repro = mode == QaSupervisorMode.Disabled
            ? null
            : new QaReproReportWriter(reproDir);
        QaSupervisorHost? supervisorHost = mode == QaSupervisorMode.Disabled
            ? null
            : new QaSupervisorHost(mode, supervisor, repro, rateLimiter);

        string reviewDir = Path.Combine(reportDir, "supervisor-reviews");
        string reviewReproDir = Path.Combine(reportDir, "supervisor-review-repro");
        var lifeReview = new QaLifeReviewHost(
            new QaLifeReviewWriter(reviewDir),
            new QaReproReportWriter(reviewReproDir));

        return new QaSupervisorRunHosts(supervisorHost, lifeReview);
    }

    public static QaSupervisorHost CreateHost(string reportDir)
    {
        QaSupervisorHost? host = CreateHosts(reportDir, QaLifeReviewInterval.ParseFromEnvironment()).Supervisor;
        return host
            ?? new QaSupervisorHost(QaSupervisorMode.Disabled, new NoOpSupervisor(), reproWriter: null);
    }
}