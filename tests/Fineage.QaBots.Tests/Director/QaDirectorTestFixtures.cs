using Fineage.QaBots.Brain;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Panel;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Tests.Director;

public static class QaDirectorTestFixtures
{
    public static QaWorldSnapshot TiSnap(int level = 1) =>
        new(
            1,
            -71338,
            258271,
            -3104,
            80,
            100,
            40,
            50,
            level,
            0,
            0,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, level),
            [],
            DateTimeOffset.UtcNow);

    public static QaOrchestratorConfig LoadMinimalOrchestratorConfig(string secretsPath)
    {
        string yaml = Path.Combine(
            AcisClassSkillOracle.FindRepoRoot(),
            "tools",
            "Fineage.QaBots",
            "Scenarios",
            "panel-autonomous-24x7.yaml");
        if (!File.Exists(yaml))
            throw new FileNotFoundException("panel scenario yaml missing for orchestrator tests.", yaml);

        string? prevConfig = Environment.GetEnvironmentVariable(QaOrchestratorConfig.PanelConfigEnvironmentVariable);
        string? prevMode = Environment.GetEnvironmentVariable(QaPanelStartup.AccountModeVariable);
        string? prevCount = Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_BOT_COUNT");
        try
        {
            Environment.SetEnvironmentVariable(QaOrchestratorConfig.PanelConfigEnvironmentVariable, yaml);
            Environment.SetEnvironmentVariable(QaPanelStartup.AccountModeVariable, "loadtest");
            Environment.SetEnvironmentVariable("FINEAGE_QA_PANEL_BOT_COUNT", "1");
            return QaOrchestratorConfig.Load(new QaPanelSecretsStore(secretsPath));
        }
        finally
        {
            Environment.SetEnvironmentVariable(QaOrchestratorConfig.PanelConfigEnvironmentVariable, prevConfig);
            Environment.SetEnvironmentVariable(QaPanelStartup.AccountModeVariable, prevMode);
            Environment.SetEnvironmentVariable("FINEAGE_QA_PANEL_BOT_COUNT", prevCount);
        }
    }
}