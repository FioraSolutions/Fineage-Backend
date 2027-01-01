namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorStartup
{
    public static void ValidateForRunner(QaSupervisorMode mode)
    {
        if (mode != QaSupervisorMode.Http)
            return;

        _ = QaSupervisorHttpSettings.LoadValidatedFromEnvironment();
    }
}