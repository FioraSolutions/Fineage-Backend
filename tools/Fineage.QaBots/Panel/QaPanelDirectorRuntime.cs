using Fineage.QaBots.Director;

namespace Fineage.QaBots.Panel;

public sealed class QaPanelDirectorRuntime : IDisposable
{
    readonly QaPanelSecretsStore _secrets;
    readonly QaPanelDirectorBudget _budget;
    readonly object _settingsGate = new();
    QaPanelDirectorSettings _settings = new();
    IDisposable? _ownedDirector;
    IQaLlmDirector? _activeDirector;
    QaDirectorTelemetry _lastTelemetry = new(default, "", null, null, false, null);
    string? _lastError;
    string? _lastDecision;
    int _rejectedGoalsCount;
    string? _cachedDirectorApiKey;
    string? _cachedDirectorApiKeyHost;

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
            {
                QaPanelDirectorSettings copy = Clone(_settings);
                copy.LastError = _lastError;
                copy.LastDecision = _lastDecision;
                copy.LastGoalKind = _lastTelemetry.Goal?.Kind.ToString();
                copy.LastGoalLatencyMs = _lastTelemetry.Latency?.TotalMilliseconds;
                copy.LastCallUtc = _lastTelemetry.At == default ? null : _lastTelemetry.At;
                copy.RejectedGoalsCount = _rejectedGoalsCount;
                copy.HttpCallsInWindow = _budget.Hourly.CallsInWindow;
                return copy;
            }
        }
    }

    public QaPanelDirectorBudget Budget => _budget;

    public void UpdateSettings(QaPanelDirectorSettings settings)
    {
        lock (_settingsGate)
        {
            QaPanelDirectorSettings normalized = Normalize(settings);
            if (normalized.PanelMode == QaPanelDirectorPanelMode.Active && HasDirectorKeyLocked())
                _ = BuildHttpDirector(normalized);

            _settings = Clone(normalized);
            RebuildDirectorLocked();
        }
    }

    public void NotifySecretsChanged()
    {
        lock (_settingsGate)
        {
            _cachedDirectorApiKey = null;
            _cachedDirectorApiKeyHost = null;
            RebuildDirectorLocked();
        }
    }

    public IQaDirectorHost CreateHost() =>
        new QaDirectorDeferredHost(() =>
        {
            lock (_settingsGate)
                return CreateServiceLocked();
        });

    QaDirectorService? CreateServiceLocked()
    {
        if (_settings.PanelMode == QaPanelDirectorPanelMode.Disabled)
            return null;

        return new QaDirectorService(
            () => _activeDirector,
            _budget,
            () => _settings.ToRuntimeSettings(HasDirectorKeyLocked()),
            telemetry: t =>
            {
                _lastTelemetry = t;
                _lastError = t.Ok ? null : t.Error;
                _lastDecision = t.Goal is not null
                    ? $"{t.Goal.Kind}:{t.Goal.HuntingGroundId ?? t.Goal.NpcTemplateId?.ToString()}"
                    : t.Ok
                        ? "accepted"
                        : t.Error;
                if (!t.Ok && !string.IsNullOrWhiteSpace(t.Error))
                    _rejectedGoalsCount++;
            });
    }

    void RebuildDirectorLocked()
    {
        IDisposable? nextOwned = null;
        try
        {
            if (_settings.PanelMode == QaPanelDirectorPanelMode.Active && HasDirectorKeyLocked())
                nextOwned = BuildHttpDirector(_settings);
            _activeDirector = nextOwned as IQaLlmDirector ?? new OfflineQaLlmDirector();
        }
        catch (Exception ex)
        {
            _lastError = ex.Message;
            _activeDirector = new OfflineQaLlmDirector();
            nextOwned?.Dispose();
            nextOwned = null;
        }

        _ownedDirector?.Dispose();
        _ownedDirector = nextOwned;
    }

    OpenAiCompatibleQaLlmDirector BuildHttpDirector(QaPanelDirectorSettings settings)
    {
        Uri endpoint = QaDirectorHttpUrlPolicy.ParseAndValidate(settings.ProviderBaseUrl);
        string host = QaPanelSecretsStore.NormalizeProviderHost(settings.ProviderBaseUrl);
        if (_cachedDirectorApiKeyHost != host || string.IsNullOrWhiteSpace(_cachedDirectorApiKey))
        {
            _cachedDirectorApiKey = _secrets.ReadDirectorApiKey(settings.ProviderBaseUrl);
            _cachedDirectorApiKeyHost = host;
        }

        string? apiKey = _cachedDirectorApiKey
            ?? throw new InvalidOperationException("director API key is not configured.");
        return new OpenAiCompatibleQaLlmDirector(
            endpoint,
            apiKey,
            settings.Model,
            (prompt, completion) => _budget.AddTokenUsage(prompt, completion),
            requestTimeout: TimeSpan.FromSeconds(40));
    }

    bool HasDirectorKeyLocked() =>
        !string.IsNullOrWhiteSpace(_secrets.ReadDirectorApiKey(_settings.ProviderBaseUrl));

    static QaPanelDirectorSettings Normalize(QaPanelDirectorSettings s)
    {
        if (s.MaxCallsPerHour <= 0 || s.MaxCallsPerDay <= 0)
            throw new InvalidOperationException("director hourly/daily call limits must be greater than zero.");

        return s;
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