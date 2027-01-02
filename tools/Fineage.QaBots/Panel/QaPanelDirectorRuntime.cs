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
    Dictionary<string, string> _cachedDirectorKeysByHost = new(StringComparer.OrdinalIgnoreCase);

    public QaPanelDirectorRuntime(QaPanelSecretsStore secrets)
    {
        _secrets = secrets;
        _budget = new QaPanelDirectorBudget(new QaPanelHourlyBudget(), new QaPanelDailyBudget());
        RefreshDirectorKeyCacheLocked();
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
            QaPanelDirectorSettings previous = Clone(_settings);
            _settings = Clone(normalized);
            try
            {
                if (normalized.PanelMode == QaPanelDirectorPanelMode.Active && HasDirectorKeyLocked())
                    _ = BuildHttpDirector(normalized);

                RebuildDirectorLocked();
            }
            catch
            {
                _settings = previous;
                RebuildDirectorLocked();
                throw;
            }
        }
    }

    public void NotifySecretsChanged()
    {
        lock (_settingsGate)
        {
            RefreshDirectorKeyCacheLocked();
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
        if (!_cachedDirectorKeysByHost.TryGetValue(host, out string? apiKey) || string.IsNullOrWhiteSpace(apiKey))
            throw new InvalidOperationException("director API key is not configured.");

        return new OpenAiCompatibleQaLlmDirector(
            endpoint,
            apiKey.Trim(),
            settings.Model,
            (prompt, completion) => _budget.AddTokenUsage(prompt, completion),
            requestTimeout: TimeSpan.FromSeconds(40));
    }

    bool HasDirectorKeyLocked()
    {
        if (!TryGetProviderHostLocked(out string? host) || host is null)
            return false;

        return _cachedDirectorKeysByHost.TryGetValue(host, out string? key) && !string.IsNullOrWhiteSpace(key);
    }

    bool TryGetProviderHostLocked(out string? host)
    {
        host = null;
        try
        {
            host = QaPanelSecretsStore.NormalizeProviderHost(_settings.ProviderBaseUrl);
            return true;
        }
        catch
        {
            return false;
        }
    }

    void RefreshDirectorKeyCacheLocked()
    {
        _cachedDirectorKeysByHost = new Dictionary<string, string>(
            _secrets.CopyDirectorApiKeysByHost(),
            StringComparer.OrdinalIgnoreCase);
    }

    static QaPanelDirectorSettings Normalize(QaPanelDirectorSettings s)
    {
        if (s.MaxCallsPerHour <= 0 || s.MaxCallsPerDay <= 0)
            throw new InvalidOperationException("director hourly/daily call limits must be greater than zero.");

        _ = QaDirectorHttpUrlPolicy.ParseAndValidate(s.ProviderBaseUrl);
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