using Fineage.QaBots.Director;

namespace Fineage.QaBots.Panel;

public enum QaPanelDirectorPanelMode
{
    Disabled,
    Offline,
    Active,
}

public sealed class QaPanelDirectorSettings
{
    public const string DefaultModel = QaDirectorHttpDefaults.DefaultModel;
    public const string DefaultOpenRouterBaseUrl = QaDirectorHttpDefaults.DefaultOpenRouterBaseUrl;

    public QaPanelDirectorPanelMode PanelMode { get; set; } = QaPanelDirectorPanelMode.Disabled;
    public string ProviderBaseUrl { get; set; } = DefaultOpenRouterBaseUrl;
    public string Model { get; set; } = DefaultModel;
    public int MaxCallsPerHour { get; set; } = 30;
    public long MaxTokensPerHour { get; set; } = 250_000;
    public int MaxCallsPerDay { get; set; } = 200;
    public long MaxTokensPerDay { get; set; } = 2_000_000;

    public QaDirectorRuntimeSettings ToRuntimeSettings(bool apiKeyConfigured) =>
        new(
            Enabled: PanelMode != QaPanelDirectorPanelMode.Disabled,
            MaxCallsPerHour: MaxCallsPerHour > 0 ? MaxCallsPerHour : 30,
            MaxTokensPerHour: MaxTokensPerHour >= 0 ? MaxTokensPerHour : 250_000,
            MaxCallsPerDay: MaxCallsPerDay > 0 ? MaxCallsPerDay : 200,
            MaxTokensPerDay: MaxTokensPerDay >= 0 ? MaxTokensPerDay : 2_000_000);
}