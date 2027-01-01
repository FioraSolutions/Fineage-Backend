using Fineage.QaBots.Director;

namespace Fineage.QaBots.Panel;

public sealed class QaPanelDirectorRuntime : IDisposable
{
    readonly QaPanelSecretsStore _secrets;
    readonly QaPanelDirectorBudget _budget;
    readonly object _settingsGate = new();
    QaPanelDirectorSettings _settings = new();
    IDisposable? _ownedDirector;
    IQaLlmDirector _director = new OfflineQaLlmDirector();
    QaDirectorService? _service;

    public QaPanelDirectorRuntime(QaPanelSecretsStore secrets)
    {
        _secrets = secrets;
        _budget = new QaPanelDirectorBudget(new QaPanelHourlyBudget(), new QaPanelDailyBudget());
        RebuildDirectorLocked();
    }

    public QaPanelDirectorSettings Settings
    {
        get
        {
            lock (_settingsGate)
                return Clone(_settings);
        }
    }

    public QaPanelDirectorBudget Budget => _budget;

    public void UpdateSettings(QaPanelDirectorSettings settings)
    {
        lock (_settingsGate)
        {
            _settings = Clone(settings);
            RebuildDirectorLocked();
        }
    }

    public void NotifySecretsChanged()
    {
        lock (_settingsGate)
            RebuildDirectorLocked();
    }

    public IQaDirectorHost CreateHost()
    {
        lock (_settingsGate)
        {
            if (_service is null)
                return NullQaDirectorHost.Instance;
            return new QaDirectorHost(_service);
        }
    }

    void RebuildDirectorLocked()
    {
        _ownedDirector?.Dispose();
        _ownedDirector = null;

        string? apiKey = _secrets.ReadApiKey();
        bool hasKey = !string.IsNullOrWhiteSpace(apiKey);
        QaDirectorRuntimeSettings runtime = _settings.ToRuntimeSettings(hasKey);

        if (_settings.PanelMode == QaPanelDirectorPanelMode.Active && hasKey)
        {
            var http = new OpenAiCompatibleQaLlmDirector(
                new Uri(_settings.ProviderBaseUrl),
                apiKey!,
                _settings.Model,
                (prompt, completion) => _budget.RecordActualTokens(prompt, completion),
                requestTimeout: TimeSpan.FromSeconds(40));
            _ownedDirector = http;
            _director = http;
        }
        else
        {
            _director = new OfflineQaLlmDirector();
        }

        _service = new QaDirectorService(_director, _budget, () => _settings.ToRuntimeSettings(hasKey));
    }

    static QaPanelDirectorSettings Clone(QaPanelDirectorSettings s) =>
        new()
        {
            PanelMode = s.PanelMode,
            ProviderBaseUrl = s.ProviderBaseUrl,
            Model = s.Model,
            MaxCallsPerHour = s.MaxCallsPerHour,
            MaxTokensPerHour = s.MaxTokensPerHour,
            MaxCallsPerDay = s.MaxCallsPerDay,
            MaxTokensPerDay = s.MaxTokensPerDay,
        };

    public void Dispose()
    {
        lock (_settingsGate)
            _ownedDirector?.Dispose();
    }
}