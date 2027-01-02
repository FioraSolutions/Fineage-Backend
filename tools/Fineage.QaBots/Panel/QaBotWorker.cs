using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Models;
using Fineage.QaBots;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Soak;
using Fineage.QaBots.Navigation;
using Fineage.QaBots.Supervisor;
using Fineage.QaBots.Director;
using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots.Panel;

public sealed class QaBotWorker : IAsyncDisposable
{
    readonly QaOrchestratorConfig _config;
    readonly QaPanelSupervisorRuntime _supervisorRuntime;
    readonly QaPanelDirectorRuntime _directorRuntime;
    readonly QaPanelEventFeed _feed;
    readonly NavigationHotspotStore _navigationHotspots;
    readonly TimeProvider _time;
    readonly Func<bool> _emergencyStopEngaged;
    readonly QaBotLiveSnapshot _snapshot;
    readonly object _controlGate = new();
    CancellationTokenSource? _runCts;
    Task? _loopTask;
    int _anomalyCount;

    public QaBotWorker(
        int botId,
        QaOrchestratorConfig config,
        QaPanelSupervisorRuntime supervisorRuntime,
        QaPanelDirectorRuntime directorRuntime,
        QaPanelEventFeed feed,
        NavigationHotspotStore navigationHotspots,
        Func<bool> emergencyStopEngaged,
        TimeProvider? time = null)
    {
        BotId = botId;
        _config = config;
        _supervisorRuntime = supervisorRuntime;
        _directorRuntime = directorRuntime;
        _feed = feed;
        _navigationHotspots = navigationHotspots;
        _emergencyStopEngaged = emergencyStopEngaged;
        _time = time ?? TimeProvider.System;
        _snapshot = new QaBotLiveSnapshot { BotId = botId };
    }

    public int BotId { get; }
    public QaBotLiveSnapshot Snapshot => _snapshot;

    public void Start()
    {
        lock (_controlGate)
        {
            if (_emergencyStopEngaged())
            {
                _snapshot.Status = QaBotWorkerStatus.Stopped;
                return;
            }

            if (_loopTask is { IsCompleted: false })
                return;
            _runCts = new CancellationTokenSource();
            _snapshot.Status = QaBotWorkerStatus.Running;
            _snapshot.LastError = null;
            _loopTask = Task.Run(() => RunForeverAsync(_runCts.Token));
        }
    }

    public void SignalEmergencyStop()
    {
        lock (_controlGate)
            _runCts?.Cancel();
    }

    public async Task StopAsync()
    {
        Task? task;
        CancellationTokenSource? cts;
        lock (_controlGate)
        {
            task = _loopTask;
            cts = _runCts;
            _snapshot.Status = QaBotWorkerStatus.Stopped;
        }

        if (cts is not null)
            await cts.CancelAsync();

        if (task is not null)
        {
            try
            {
                await task.ConfigureAwait(false);
            }
            catch
            {
                /* expected on cancel */
            }
        }
    }

    public async Task RestartAsync()
    {
        await StopAsync().ConfigureAwait(false);
        if (_emergencyStopEngaged())
        {
            _snapshot.Status = QaBotWorkerStatus.Stopped;
            return;
        }

        _snapshot.RestartCount++;
        Start();
    }

    async Task RunForeverAsync(CancellationToken outerCt)
    {
        int backoffSeconds = 3;
        while (!outerCt.IsCancellationRequested)
        {
            try
            {
                await RunSessionAsync(outerCt).ConfigureAwait(false);
                backoffSeconds = 3;
            }
            catch (OperationCanceledException) when (outerCt.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _snapshot.Status = QaBotWorkerStatus.Error;
                _snapshot.LastError = ex.Message;
                AppendLog("error", ex.Message);
                _snapshot.RestartCount++;
            }

            if (outerCt.IsCancellationRequested)
                break;

            _snapshot.Status = QaBotWorkerStatus.Reconnecting;
            AppendLog("warn", $"reconnecting in {backoffSeconds}s");
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(backoffSeconds), outerCt).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }

            backoffSeconds = Math.Min(backoffSeconds * 2, 300);
        }

        _snapshot.Status = QaBotWorkerStatus.Stopped;
    }

    async Task RunSessionAsync(CancellationToken ct)
    {
        var scenario = _config.Scenario;
        QaServerValidationResult env = QaServerValidator.ValidateEnvironment(scenario);
        if (!env.Ok)
            throw new InvalidOperationException($"{env.FailureCode}: {env.Detail}");

        string runId = $"{_config.RunId}-b{BotId}";
        LoadScenario loadScenario = QaPanelFleetBootstrap.BuildLoadScenario(
            scenario,
            runId,
            _config.AccountMode,
            _config.Credentials);
        var peers = new BotPeerDirectory();
        var gatekeepers = QaFleetBootstrap.ResolveGatekeepers(loadScenario);
        var stats = new BotStats { BotId = BotId };
        await using var client = new FineageBotClient(loadScenario, BotId, stats, peers, gatekeepers)
        {
            PlaintextTransport = _config.PlaintextTransport
        };

        _snapshot.Account = client.Account;
        _snapshot.CharacterName = client.CharacterName;
        _snapshot.Status = QaBotWorkerStatus.Running;
        AppendLog("info", "connecting");

        await client.ConnectAndEnterAsync(ct).ConfigureAwait(false);
        await QaRunCoordinator.WaitForSelfTrackedAsync(client, ct).ConfigureAwait(false);

        var trace = new QaTraceRingBuffer();
        var channel = new QaActionChannel(
            client,
            trace,
            navigationHotspots: _navigationHotspots,
            botDisplayName: string.IsNullOrWhiteSpace(client.CharacterName) ? $"bot-{BotId}" : client.CharacterName);
        var rng = new Random(scenario.Seed * 7919 + BotId * 31 + 17);
        var lifeReviewInterval = new QaLifeReviewInterval(_config.LifeReviewInterval);
        var ctx = new QaBehaviorContext(scenario, client, channel, rng, new QaInventoryLedger(), lifeReviewInterval)
        {
            RunId = runId,
            RunTime = _time,
            DirectorHost = _directorRuntime.CreateHost(),
        };
        ctx.Ledger.Note(QaInventoryChangeCause.Initial, "panel enter world");

        QaWorldSnapshot snap = await channel.ObserveAsync(ct).ConfigureAwait(false);
        RefreshSnapshot(snap, ctx, action: "enter_world");
        QaServerValidationResult state = QaServerValidator.ValidateCharacterState(
            scenario,
            snap,
            allowPanelResumeAboveExpectedLevel: true);
        if (!state.Ok)
            throw new InvalidOperationException($"{state.FailureCode}: {state.Detail}");

        var reproSink = new QaPanelReproSink(_feed);
        await using var supervisorHost = _supervisorRuntime.CreateHost(reproSink);
        var lifeReviewSink = new QaPanelLifeReviewSink(_feed);
        var lifeReviewHost = new QaLifeReviewHost(new QaPanelLifeReviewWriter(lifeReviewSink), suspiciousReproWriter: null);
        var invariantRunner = QaInvariantRunner.CreateDefault(new InventoryPersistenceInvariant());
        var behavior = QaBehaviorCatalog.Resolve(AutonomousProgressionBehavior.NameConst);
        var step = scenario.Steps.FirstOrDefault()
            ?? throw new InvalidOperationException("panel scenario requires at least one step.");

        ctx.CurrentStep = step;
        ctx.CurrentStepId = step.Id;
        _snapshot.CurrentGoal = $"target L{step.TargetLevel ?? scenario.TargetLevel ?? 12}";
        _snapshot.CurrentAction = step.Behavior;

        using var telemetryCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        async Task PublishLiveTelemetryAsync(CancellationToken telemetryCt)
        {
            if (client.Stats.Disconnected)
                return;
            try
            {
                QaWorldSnapshot live = await channel.ObserveAsync(telemetryCt).ConfigureAwait(false);
                RefreshSnapshot(live, ctx, ResolveActiveActionLabel(ctx, step));
            }
            catch (OperationCanceledException) when (telemetryCt.IsCancellationRequested)
            {
                /* expected */
            }
            catch
            {
                /* transient observe failures */
            }
        }

        Task telemetryTask = QaPeriodicTelemetryPublisher.RunAsync(
            PublishLiveTelemetryAsync,
            TimeSpan.FromSeconds(1),
            telemetryCts.Token);

        while (!ct.IsCancellationRequested)
        {
            if (client.Stats.Disconnected)
                throw new InvalidOperationException("zone disconnected");

            using var stepBudget = CancellationTokenSource.CreateLinkedTokenSource(ct);
            stepBudget.CancelAfter(QaScenarioTiming.StepBudget(scenario));
            QaActionResult result;
            try
            {
                result = await behavior.ExecuteAsync(ctx, stepBudget.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                result = new QaActionResult.Timeout(AutonomousProgressionExecutor.SliceZeroProgressDetail);
            }

            snap = await channel.ObserveAsync(ct).ConfigureAwait(false);
            string actionLabel = ResolveActiveActionLabel(ctx, step);
            RefreshSnapshot(snap, ctx, actionLabel);

            QaSupervisorBridge.RefreshSignals(ctx, _time);
            QaSupervisorBridge.ObserveDisplacementStall(
                supervisorHost, ctx, snap, behavior, runId, _config.CommitSha, _time);
            QaSupervisorBridge.ObserveDeathBurst(supervisorHost, ctx, snap, runId, _config.CommitSha, _time);
            QaLifeReviewBridge.ObserveAfterStep(
                lifeReviewHost, ctx, snap, behavior, runId, _config.CommitSha, _time);

            foreach (QaInvariantFinding finding in invariantRunner.CheckAll(ctx, snap))
            {
                RecordAnomaly(finding.ErrorCode, finding.Summary);
                QaSupervisorBridge.ObserveInvariantFinding(
                    supervisorHost, ctx, snap, finding, runId, _config.CommitSha);
            }

            if (AutonomousProgressionBehavior.IsSliceContinuation(result))
            {
                AppendLog("info", "autonomous slice ok");
                continue;
            }

            if (AutonomousProgressionBehavior.IsSliceZeroProgress(result))
            {
                string stallDetail = ((QaActionResult.Timeout)result).Detail;
                ctx.AutonomousState.DirectorSliceStallSignal = true;
                ctx.AutonomousState.DirectorStallLatchConsumed = false;
                RecordAnomaly("slice_stall", stallDetail);
                AppendLog("warn", stallDetail);
                continue;
            }

            if (result is QaActionResult.Ok)
            {
                AppendLog("info", "autonomous step ok");
                continue;
            }

            string code = result switch
            {
                QaActionResult.Timeout => "timeout",
                QaActionResult.Refused r => r.Code,
                QaActionResult.ConfigurationError c => c.Code,
                QaActionResult.Stopped s => s.Reason,
                _ => "step_failed"
            };
            string detail = result switch
            {
                QaActionResult.Timeout t => t.Detail,
                QaActionResult.Refused r => r.Detail,
                QaActionResult.ConfigurationError c => c.Detail,
                QaActionResult.Stopped s => s.Detail,
                _ => result.ToString() ?? "unknown"
            };

            RecordAnomaly(code, detail);
            QaSupervisorBridge.ObserveStepFailure(
                supervisorHost, ctx, snap, code, detail, runId, _config.CommitSha, _time);
            AppendLog("warn", $"{code}: {detail}");

            if (result is QaActionResult.ConfigurationError or QaActionResult.Stopped)
                throw new InvalidOperationException($"{code}: {detail}");
        }

        await telemetryCts.CancelAsync().ConfigureAwait(false);
        try
        {
            await telemetryTask.ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            /* expected */
        }
    }

    static string ResolveActiveActionLabel(QaBehaviorContext ctx, QaScenarioStep step) =>
        ctx.AutonomousState.ActiveActionLabel
        ?? ctx.AutonomousState.LastMode?.ToString()
        ?? step.Behavior;

    void RefreshSnapshot(QaWorldSnapshot snap, QaBehaviorContext ctx, string action)
    {
        _snapshot.Level = snap.Level;
        _snapshot.ClassId = snap.ClassId;
        _snapshot.X = snap.X;
        _snapshot.Y = snap.Y;
        _snapshot.Z = snap.Z;
        _snapshot.ZoneRegion = $"world ({snap.X},{snap.Y})";
        _snapshot.Kills = ctx.Bot.ObservationLog.Tracker.KillsBySelf;
        _snapshot.Deaths = ctx.Bot.ObservationLog.Tracker.SelfDeaths;
        _snapshot.Adena = snap.Inventory.Adena;
        _snapshot.CurrentAction = action;
        _snapshot.CurrentQuestId = ctx.CurrentQuestIdForReport;
        _snapshot.AnomalyCount = _anomalyCount;
        _snapshot.LastUpdatedAt = _time.GetUtcNow();
    }

    void RecordAnomaly(string code, string summary)
    {
        Interlocked.Increment(ref _anomalyCount);
        _snapshot.AnomalyCount = _anomalyCount;
        _snapshot.Anomalies.Add(new QaBotAnomalyLine(_time.GetUtcNow(), code, summary));
    }

    void AppendLog(string level, string message) =>
        _snapshot.Logs.Add(new QaBotLogLine(_time.GetUtcNow(), level, message));

    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
    }
}