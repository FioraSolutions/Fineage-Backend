using Fineage.QaBots.Supervisor;

namespace Fineage.QaBots.Panel;

public sealed class QaPanelSupervisorRuntime : IDisposable
{
    readonly QaPanelSecretsStore _secrets;
    readonly QaPanelHourlyBudget _hourly;
    readonly QaMutableSupervisorSlot _slot = new();
    readonly QaPanelSupervisorRateLimiter _sharedLimiter;
    readonly object _settingsGate = new();
    QaPanelSupervisorSettings _settings = new();
    IDisposable? _ownedSupervisor;

    public QaPanelSupervisorRuntime(QaPanelSecretsStore secrets, QaPanelHourlyBudget hourly)
    {
        _secrets = secrets;
        _hourly = hourly;
        _sharedLimiter = new QaPanelSupervisorRateLimiter(_hourly, () => Settings);
        RebuildSupervisorLocked();
    }

    public QaPanelSupervisorSettings Settings
    {
        get
        {
            lock (_settingsGate)
                return Clone(_settings);
        }
    }

    public QaPanelHourlyBudget HourlyBudget => _hourly;

    public void UpdateSettings(QaPanelSupervisorSettings settings)
    {
        lock (_settingsGate)
        {
            _settings = Clone(settings);
            RebuildSupervisorLocked();
        }
    }

    public void NotifySecretsChanged()
    {
        lock (_settingsGate)
            RebuildSupervisorLocked();
    }

    public QaSupervisorHost CreateHost(IQaSupervisorReproWriter reproWriter)
    {
        QaPanelSupervisorSettings s = Settings;
        bool key = _secrets.ReadApiKey() is not null;
        var mode = s.ResolveSupervisorMode(key);
        return new QaSupervisorHost(mode, _slot, reproWriter, _sharedLimiter);
    }

    void RebuildSupervisorLocked()
    {
        _ownedSupervisor?.Dispose();
        _ownedSupervisor = null;

        string? apiKey = _secrets.ReadApiKey();
        bool hasKey = !string.IsNullOrWhiteSpace(apiKey);
        QaSupervisorMode mode = _settings.ResolveSupervisorMode(hasKey);

        if (mode == QaSupervisorMode.Disabled)
        {
            _slot.Replace(new NoOpSupervisor());
            return;
        }

        if (mode != QaSupervisorMode.Http || !hasKey)
        {
            _slot.Replace(new OfflineHeuristicSupervisor());
            return;
        }

        var http = new OpenAiCompatibleHttpSupervisor(
            new Uri(_settings.ProviderBaseUrl),
            apiKey!,
            _settings.Model,
            (prompt, completion) => _hourly.RecordActualTokens(prompt, completion),
            requestTimeout: TimeSpan.FromSeconds(40));
        var hybrid = new QaPanelHybridSupervisor(http, _sharedLimiter);
        _ownedSupervisor = hybrid;
        _slot.Replace(hybrid, hybrid);
    }

    static QaPanelSupervisorSettings Clone(QaPanelSupervisorSettings s) =>
        new()
        {
            PanelMode = s.PanelMode,
            ProviderBaseUrl = s.ProviderBaseUrl,
            Model = s.Model,
            MaxCallsPerHour = s.MaxCallsPerHour,
            MaxTokensPerHour = s.MaxTokensPerHour
        };

    public void Dispose()
    {
        lock (_settingsGate)
            _ownedSupervisor?.Dispose();
        _slot.Dispose();
    }
}