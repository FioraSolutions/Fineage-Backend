using System.Text.Json.Serialization;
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

    public string? LastError { get; set; }

    public string? LastDecision { get; set; }

    public string? LastGoalKind { get; set; }

    public double? LastGoalLatencyMs { get; set; }

    public DateTimeOffset? LastCallUtc { get; set; }

    public int RejectedGoalsCount { get; set; }

    public int HttpCallsInWindow { get; set; }

    public QaDirectorRuntimeSettings ToRuntimeSettings(bool apiKeyConfigured) =>
        new(
            Enabled: PanelMode == QaPanelDirectorPanelMode.Active && apiKeyConfigured,
            MaxCallsPerHour: MaxCallsPerHour,
            MaxTokensPerHour: MaxTokensPerHour,
            MaxCallsPerDay: MaxCallsPerDay,
            MaxTokensPerDay: MaxTokensPerDay);
}