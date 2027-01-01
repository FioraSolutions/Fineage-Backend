using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots.Panel;

public sealed class QaOrchestratorConfig
{
    public const string PanelConfigEnvironmentVariable = "FINEAGE_QA_PANEL_CONFIG";

    public required QaScenario Scenario { get; init; }
    public int BotCount { get; init; } = 1;
    public string RunId { get; init; } = "panel";
    public string CommitSha { get; init; } = "panel";
    public TimeSpan LifeReviewInterval { get; init; } = QaLifeReviewInterval.DefaultDuration;
    public bool PlaintextTransport { get; init; }

    public static QaOrchestratorConfig LoadFromEnvironment()
    {
        string scenarioPath = Environment.GetEnvironmentVariable(PanelConfigEnvironmentVariable)
            ?? DefaultScenarioPath();

        bool allowRemote = string.Equals(
            Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_ALLOW_REMOTE_ENDPOINTS"),
            "1",
            StringComparison.OrdinalIgnoreCase);
        var scenario = QaScenarioLoader.Load(scenarioPath, allowRemoteEndpoints: allowRemote);
        int botCount = scenario.BotCount;
        if (int.TryParse(Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_BOT_COUNT"), out int envCount)
            && envCount > 0)
        {
            botCount = envCount;
        }

        scenario.BotCount = botCount;
        var lifeReview = QaLifeReviewInterval.ParseFromEnvironment();
        bool plaintext = string.Equals(
            Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_PLAINTEXT_TRANSPORT"),
            "1",
            StringComparison.OrdinalIgnoreCase);

        string? loginHost = Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_LOGIN_HOST");
        if (!string.IsNullOrWhiteSpace(loginHost))
            scenario.LoginHost = loginHost.Trim();

        if (int.TryParse(Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_LOGIN_PORT"), out int loginPort))
            scenario.LoginPort = loginPort;
        if (int.TryParse(Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_ZONE_PORT"), out int zonePort))
            scenario.ZonePort = zonePort;

        return new QaOrchestratorConfig
        {
            Scenario = scenario,
            BotCount = botCount,
            LifeReviewInterval = lifeReview.Duration,
            PlaintextTransport = plaintext
        };
    }

    static string DefaultScenarioPath()
    {
        string? dir = AppContext.BaseDirectory;
        string candidate = Path.Combine(dir, "Scenarios", "panel-autonomous-24x7.yaml");
        if (File.Exists(candidate))
            return candidate;

        return Path.Combine(
            AcisClassSkillOracle.FindRepoRoot(),
            "tools",
            "Fineage.QaBots",
            "Scenarios",
            "panel-autonomous-24x7.yaml");
    }
}