using Fineage.QaBots.Supervisor;

namespace Fineage.QaBots.Panel;

public enum QaPanelSupervisorPanelMode
{
    Disabled,
    StuckAndLifeReview,
    Active,
}

public sealed class QaPanelSupervisorSettings
{
    public const string DefaultDeepSeekBaseUrl = "https://api.deepseek.com/v1";
    public const string DefaultModel = "deepseek-chat";

    public QaPanelSupervisorPanelMode PanelMode { get; set; } = QaPanelSupervisorPanelMode.StuckAndLifeReview;
    public string ProviderBaseUrl { get; set; } = DefaultDeepSeekBaseUrl;
    public string Model { get; set; } = DefaultModel;
    public int MaxCallsPerHour { get; set; } = 60;
    public long MaxTokensPerHour { get; set; } = 500_000;

    public QaSupervisorMode ResolveSupervisorMode(bool apiKeyConfigured) =>
        PanelMode switch
        {
            QaPanelSupervisorPanelMode.Disabled => QaSupervisorMode.Disabled,
            QaPanelSupervisorPanelMode.StuckAndLifeReview => QaSupervisorMode.Offline,
            QaPanelSupervisorPanelMode.Active when apiKeyConfigured => QaSupervisorMode.Http,
            QaPanelSupervisorPanelMode.Active => QaSupervisorMode.Offline,
            _ => QaSupervisorMode.Offline
        };
}