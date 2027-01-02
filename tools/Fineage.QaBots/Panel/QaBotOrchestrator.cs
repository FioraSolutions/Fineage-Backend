using Fineage.QaBots.Navigation;

namespace Fineage.QaBots.Panel;

public sealed class QaBotOrchestrator : IAsyncDisposable
{
    readonly QaOrchestratorConfig _config;
    readonly QaPanelSupervisorRuntime _supervisorRuntime;
    readonly QaPanelDirectorRuntime _directorRuntime;
    readonly QaPanelEventFeed _feed;
    readonly NavigationHotspotStore _navigationHotspots;
    readonly List<QaBotWorker> _workers = [];
    volatile bool _emergencyStopEngaged;

    public QaBotOrchestrator(
        QaOrchestratorConfig config,
        QaPanelSupervisorRuntime supervisorRuntime,
        QaPanelDirectorRuntime directorRuntime,
        QaPanelEventFeed feed,
        NavigationHotspotStore? navigationHotspots = null)
    {
        _config = config;
        _supervisorRuntime = supervisorRuntime;
        _directorRuntime = directorRuntime;
        _feed = feed;
        _navigationHotspots = navigationHotspots
            ?? new NavigationHotspotStore(jsonlPath: NavigationHotspotStore.ResolveDefaultJsonlPath());
        for (int i = 0; i < config.BotCount; i++)
            _workers.Add(new QaBotWorker(
                i,
                config,
                supervisorRuntime,
                directorRuntime,
                feed,
                _navigationHotspots,
                () => _emergencyStopEngaged));
    }

    public bool EmergencyStopEngaged => _emergencyStopEngaged;

    public NavigationHotspotStore NavigationHotspots => _navigationHotspots;

    public QaPanelSupervisorRuntime SupervisorRuntime => _supervisorRuntime;

    public QaPanelDirectorRuntime DirectorRuntime => _directorRuntime;

    public QaPanelEventFeed Feed => _feed;

    public IReadOnlyList<QaBotWorker> Workers => _workers;

    public void StartAll()
    {
        if (_emergencyStopEngaged)
            return;

        foreach (QaBotWorker worker in _workers)
            worker.Start();
    }

    public bool TryStartBot(int botId, out string? error)
    {
        if (_emergencyStopEngaged)
        {
            error = "emergency_stop_engaged";
            return false;
        }

        QaBotWorker? worker = _workers.FirstOrDefault(w => w.BotId == botId);
        if (worker is null)
        {
            error = "not_found";
            return false;
        }

        worker.Start();
        error = null;
        return true;
    }

    public async Task<(bool Ok, string? Error)> TryRestartBotAsync(int botId)
    {
        if (_emergencyStopEngaged)
            return (false, "emergency_stop_engaged");

        QaBotWorker? worker = _workers.FirstOrDefault(w => w.BotId == botId);
        if (worker is null)
            return (false, "not_found");

        await worker.RestartAsync().ConfigureAwait(false);
        if (_emergencyStopEngaged)
            return (false, "emergency_stop_engaged");
        return (true, null);
    }

    public async Task EngageEmergencyStopAsync()
    {
        _emergencyStopEngaged = true;
        foreach (QaBotWorker worker in _workers)
            worker.SignalEmergencyStop();

        await Task.WhenAll(_workers.Select(w => w.StopAsync())).ConfigureAwait(false);
    }

    public void ResetEmergencyStop()
    {
        _emergencyStopEngaged = false;
    }

    public async Task StopAllAsync()
    {
        await Task.WhenAll(_workers.Select(w => w.StopAsync())).ConfigureAwait(false);
    }

    public QaPanelSummary BuildSummary()
    {
        int online = _workers.Count(w => w.Snapshot.Status == QaBotWorkerStatus.Running);
        int kills = _workers.Sum(w => w.Snapshot.Kills);
        int deaths = _workers.Sum(w => w.Snapshot.Deaths);
        int anomalies = _workers.Sum(w => w.Snapshot.AnomalyCount);
        QaPanelSupervisorSettings supervisor = _supervisorRuntime.Settings;
        QaPanelDirectorSettings director = _directorRuntime.Settings;
        return new QaPanelSummary(
            online,
            kills,
            anomalies,
            deaths,
            supervisor.PanelMode.ToString(),
            _supervisorRuntime.HourlyBudget.CallsInWindow,
            _supervisorRuntime.HourlyBudget.TokensInWindow,
            director.PanelMode.ToString(),
            _directorRuntime.Budget.Hourly.CallsInWindow,
            _directorRuntime.Budget.Hourly.TokensInWindow,
            _directorRuntime.Budget.Daily.CallsInWindow,
            _directorRuntime.Budget.Daily.TokensInWindow,
            _emergencyStopEngaged);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAllAsync().ConfigureAwait(false);
        foreach (QaBotWorker worker in _workers)
            await worker.DisposeAsync().ConfigureAwait(false);
    }
}