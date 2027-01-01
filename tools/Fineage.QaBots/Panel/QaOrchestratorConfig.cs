using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots.Panel;

public sealed class QaOrchestratorConfig
{
    public const string PanelConfigEnvironmentVariable = "FINEAGE_QA_PANEL_CONFIG";

    public required QaScenario Scenario { get; init; }
    public required QaPanelAccountMode AccountMode { get; init; }
    public required IReadOnlyList<QaPanelBotCredential> Credentials { get; init; }
    public int BotCount { get; init; } = 1;
    public string RunId { get; init; } = "panel";
    public string CommitSha { get; init; } = "panel";
    public TimeSpan LifeReviewInterval { get; init; } = QaLifeReviewInterval.DefaultDuration;
    public bool PlaintextTransport { get; init; }

    public static QaOrchestratorConfig Load(QaPanelSecretsStore secrets)
    {
        QaPanelAccountMode accountMode = QaPanelStartup.ResolveAccountMode(secrets);
        IReadOnlyList<QaPanelBotCredential> credentials = secrets.ReadBotCredentials();

        string scenarioPath = Environment.GetEnvironmentVariable(PanelConfigEnvironmentVariable)
            ?? DefaultScenarioPath();

        bool allowRemote = accountMode == QaPanelAccountMode.Production
            || string.Equals(
                Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_ALLOW_REMOTE_ENDPOINTS"),
                "1",
                StringComparison.OrdinalIgnoreCase);

        var scenario = QaScenarioLoader.LoadForPanel(scenarioPath, allowRemoteEndpoints: allowRemote);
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

        if (accountMode == QaPanelAccountMode.LoadTest)
            scenario.Password = Fineage.LoadTest.LoadTestEnvironment.RequirePassword();

        var config = new QaOrchestratorConfig
        {
            Scenario = scenario,
            AccountMode = accountMode,
            Credentials = credentials,
            BotCount = botCount,
            LifeReviewInterval = lifeReview.Duration,
            PlaintextTransport = plaintext
        };

        QaPanelStartup.Validate(accountMode, scenario, credentials, botCount);
        return config;
    }

    [Obsolete("Use Load(QaPanelSecretsStore)")]
    public static QaOrchestratorConfig LoadFromEnvironment() =>
        Load(new QaPanelSecretsStore(QaPanelSecretsStore.ResolveDefaultPath()));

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