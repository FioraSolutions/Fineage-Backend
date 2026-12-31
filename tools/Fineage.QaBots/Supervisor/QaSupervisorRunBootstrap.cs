namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorRunBootstrap
{
    public static QaSupervisorHost CreateHost(string reportDir)
    {
        var mode = QaSupervisorFactory.ParseModeFromEnvironment();
        string recordingDir = Path.Combine(reportDir, "supervisor-recordings");
        string reproDir = Path.Combine(reportDir, "supervisor-repro");
        var rateLimiter = new QaSupervisorRateLimiter();
        var supervisor = QaSupervisorFactory.Create(
            mode,
            mode == QaSupervisorMode.Record ? recordingDir : null,
            rateLimiter);
        var repro = mode == QaSupervisorMode.Disabled
            ? null
            : new QaReproReportWriter(reproDir);
        return new QaSupervisorHost(mode, supervisor, repro, rateLimiter);
    }
}