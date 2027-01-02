using Fineage.QaBots.Navigation;

namespace Fineage.QaBots.Panel;

public sealed class QaBotOrchestrator : IAsyncDisposable
{
    readonly QaOrchestratorConfig _config;
    readonly QaPanelSupervisorRuntime _supervisorRuntime;
    readonly QaPanelEventFeed _feed;
    readonly NavigationHotspotStore _navigationHotspots;
    readonly List<QaBotWorker> _workers = [];

    public QaBotOrchestrator(
        QaOrchestratorConfig config,
        QaPanelSupervisorRuntime supervisorRuntime,
        QaPanelEventFeed feed,
        NavigationHotspotStore? navigationHotspots = null)
    {
        _config = config;
        _supervisorRuntime = supervisorRuntime;
        _feed = feed;
        _navigationHotspots = navigationHotspots
            ?? new NavigationHotspotStore(jsonlPath: NavigationHotspotStore.ResolveDefaultJsonlPath());
        for (int i = 0; i < config.BotCount; i++)
            _workers.Add(new QaBotWorker(i, config, supervisorRuntime, feed, _navigationHotspots));
    }

    public NavigationHotspotStore NavigationHotspots => _navigationHotspots;

    public QaPanelSupervisorRuntime SupervisorRuntime => _supervisorRuntime;

    public QaPanelEventFeed Feed => _feed;

    public IReadOnlyList<QaBotWorker> Workers => _workers;

    public void StartAll()
    {
        foreach (QaBotWorker worker in _workers)
            worker.Start();
    }

    public async Task StopAllAsync()
    {
        foreach (QaBotWorker worker in _workers)
            await worker.StopAsync().ConfigureAwait(false);
    }

    public QaPanelSummary BuildSummary()
    {
        int online = _workers.Count(w => w.Snapshot.Status == QaBotWorkerStatus.Running);
        int kills = _workers.Sum(w => w.Snapshot.Kills);
        int deaths = _workers.Sum(w => w.Snapshot.Deaths);
        int anomalies = _workers.Sum(w => w.Snapshot.AnomalyCount);
        QaPanelSupervisorSettings settings = _supervisorRuntime.Settings;
        return new QaPanelSummary(
            online,
            kills,
            anomalies,
            deaths,
            settings.PanelMode.ToString(),
            _supervisorRuntime.HourlyBudget.CallsInWindow,
            _supervisorRuntime.HourlyBudget.TokensInWindow);
    }

    public async ValueTask DisposeAsync()
    {
        await StopAllAsync().ConfigureAwait(false);
        foreach (QaBotWorker worker in _workers)
            await worker.DisposeAsync().ConfigureAwait(false);
    }
}