using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Metrics;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Brain;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Soak;
using Fineage.QaBots.Supervisor;
using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots;

public sealed class QaRunCoordinator
{
    public async Task<QaReport> RunAsync(
        QaScenario scenario,
        string runId,
        string commitSha,
        CancellationToken ct,
        QaRunOptions? options = null)
    {
        options ??= new QaRunOptions();
        var started = DateTimeOffset.UtcNow;

        if (scenario.Soak)
        {
            var soak = new QaSoakRunner();
            return (await soak.RunAsync(scenario, runId, commitSha, started, options, ct)).Report;
        }

        var collector = new QaAnomalyCollector();
        var inventoryInvariant = new InventoryPersistenceInvariant();
        var invariantRunner = QaInvariantRunner.CreateDefault(inventoryInvariant);
        using var wallClock = CancellationTokenSource.CreateLinkedTokenSource(ct);
        wallClock.CancelAfter(TimeSpan.FromSeconds(QaScenarioTiming.WallClockSeconds(scenario)));
        var runCt = wallClock.Token;
        string? failure = null;
        var accounts = new List<string>();
        var contexts = new List<QaBehaviorContext>();
        var clients = new List<FineageBotClient>();
        var metricsSampler = new ServerMetricsSampler();
        TimeProvider time = options.TimeProvider ?? TimeProvider.System;
        QaLifeReviewInterval lifeReviewInterval =
            options.LifeReviewInterval ?? QaLifeReviewInterval.ParseFromEnvironment();
        QaSupervisorHost? supervisorHost = options.SupervisorHost;
        QaLifeReviewHost? lifeReviewHost = options.LifeReviewHost;
        if (options.ReportDir is not null && supervisorHost is null && lifeReviewHost is null)
        {
            var hosts = QaSupervisorRunBootstrap.CreateHosts(options.ReportDir, lifeReviewInterval);
            supervisorHost = hosts.Supervisor;
            lifeReviewHost = hosts.LifeReview;
        }
        else if (lifeReviewHost is null && options.ReportDir is not null)
        {
            string reviewDir = Path.Combine(options.ReportDir, "supervisor-reviews");
            string reviewReproDir = Path.Combine(options.ReportDir, "supervisor-review-repro");
            lifeReviewHost = new QaLifeReviewHost(
                new QaLifeReviewWriter(reviewDir),
                new QaReproReportWriter(reviewReproDir));
        }

        try
        {
            var env = QaServerValidator.ValidateEnvironment(scenario);
            if (!env.Ok)
            {
                failure = $"{env.FailureCode}: {env.Detail}";
                goto Finish;
            }

            var (loadScenario, peers) = QaFleetBootstrap.BuildLoadScenario(scenario, runId);
            var gatekeepers = QaFleetBootstrap.ResolveGatekeepers(loadScenario);
            for (int i = 0; i < scenario.BotCount; i++)
            {
                var stats = new BotStats { BotId = i };
                clients.Add(new FineageBotClient(loadScenario, i, stats, peers, gatekeepers));
            }

            foreach (var client in clients)
            {
                await client.ConnectAndEnterAsync(runCt);
                await WaitForSelfTrackedAsync(client, runCt);
                accounts.Add(client.Account);
                var trace = new QaTraceRingBuffer();
                var channel = new QaActionChannel(client, trace);
                var rng = new Random(scenario.Seed * 7919 + client.BotId * 31 + 17);
                var ctx = new QaBehaviorContext(scenario, client, channel, rng, new QaInventoryLedger(), lifeReviewInterval)
                {
                    RunId = runId,
                    RunTime = time
                };
                contexts.Add(ctx);

                var snap = await channel.ObserveAsync(runCt);
                var state = QaServerValidator.ValidateCharacterState(scenario, snap);
                if (!state.Ok)
                {
                    failure = $"{state.FailureCode}: {state.Detail}";
                    goto Finish;
                }

                var (sx, sy, _) = QaScenarioFleet.HuntingSpawn(scenario, client.BotId);
                var spawn = QaServerValidator.ValidateScenarioSpawn(scenario, snap, sx, sy);
                if (!spawn.Ok)
                {
                    failure = $"{spawn.FailureCode}: {state.Detail}";
                    goto Finish;
                }

                ctx.Ledger.Note(QaInventoryChangeCause.Initial, "enter world");
            }

            foreach (var ctx in contexts)
                ctx.Fleet = contexts;

            foreach (var step in scenario.Steps)
            {
                runCt.ThrowIfCancellationRequested();
                var behavior = QaBehaviorCatalog.Resolve(step.Behavior);
                var stepTargets = contexts.Where(c => StepApplies(step, c)).ToList();
                if (stepTargets.Count == 0)
                    continue;
                var tasks = stepTargets.Select(async ctx =>
                {
                    ctx.CurrentStepId = step.Id;
                    ctx.CurrentStep = step;
                    ctx.HighSignal.Record("behavior", step.Behavior, "start", time.GetUtcNow());
                    ctx.Ledger.Note(
                        QaInventoryChangeCause.UseItem,
                        $"step {step.Id} ({step.Behavior})");

                    bool autonomous = string.Equals(
                        step.Behavior,
                        AutonomousProgressionBehavior.NameConst,
                        StringComparison.Ordinal);
                    QaActionResult result = new QaActionResult.Ok("noop");
                    do
                    {
                        using var stepBudget = CancellationTokenSource.CreateLinkedTokenSource(runCt);
                        stepBudget.CancelAfter(QaScenarioTiming.StepBudget(scenario));
                        try
                        {
                            result = await behavior.ExecuteAsync(ctx, stepBudget.Token);
                        }
                        catch (OperationCanceledException) when (!runCt.IsCancellationRequested && !autonomous)
                        {
                            string diag = QaStepDiagnostics.DescribeFleet(stepTargets);
                            return (ctx, new QaActionResult.Timeout(
                                $"step exceeded {scenario.CommandTimeoutSeconds}s command budget; {diag}"));
                        }
                        catch (OperationCanceledException) when (!runCt.IsCancellationRequested && autonomous)
                        {
                            result = new QaActionResult.Timeout(AutonomousProgressionExecutor.SliceZeroProgressDetail);
                        }
                        catch (OperationCanceledException) when (runCt.IsCancellationRequested)
                        {
                            string diag = QaStepDiagnostics.DescribeFleet(stepTargets);
                            return (ctx, new QaActionResult.Timeout(
                                $"scenario wall clock {QaScenarioTiming.WallClockSeconds(scenario)}s exceeded at step {step.Id}; {diag}"));
                        }
                    }
                    while (autonomous
                        && AutonomousProgressionBehavior.IsSliceContinuation(result)
                        && !runCt.IsCancellationRequested);

                    return (ctx, result);
                });
                foreach (var finished in await Task.WhenAll(tasks))
                {
                    var (ctx, result) = finished;
                    var snap = await ctx.Channel.ObserveAsync(runCt);
                    QaSupervisorBridge.RefreshSignals(ctx, time);
                    string resultLabel = result switch
                    {
                        QaActionResult.Ok => "ok",
                        QaActionResult.Refused => "refused",
                        QaActionResult.Timeout => "timeout",
                        _ => "unknown"
                    };
                    ctx.HighSignal.Record("behavior", step.Behavior, resultLabel, time.GetUtcNow());
                    if (supervisorHost is not null)
                    {
                        QaSupervisorBridge.ObserveDisplacementStall(
                            supervisorHost, ctx, snap, behavior, runId, commitSha, time);
                        QaSupervisorBridge.ObserveDeathBurst(supervisorHost, ctx, snap, runId, commitSha, time);
                    }

                    QaLifeReviewBridge.ObserveAfterStep(
                        lifeReviewHost, ctx, snap, behavior, runId, commitSha, time);

                    foreach (var finding in invariantRunner.CheckAll(ctx, snap))
                    {
                        collector.Add(finding, ctx.Channel.Trace, snap);
                        if (supervisorHost is not null)
                            QaSupervisorBridge.ObserveInvariantFinding(
                                supervisorHost, ctx, snap, finding, runId, commitSha);
                    }

                    if (result is QaActionResult.ConfigurationError(var cfgCode, var cfgDetail))
                    {
                        failure = $"step {step.Id} configuration_error {cfgCode}: {cfgDetail}";
                        RecordStepFailure(collector, ctx, step.Id, cfgCode, cfgDetail, snap, stuck: false);
                        goto Finish;
                    }

                    if (result is QaActionResult.Stopped(var stopReason, var stopDetail))
                    {
                        ctx.ProgressCounter++;
                        ctx.Ledger.Note(
                            QaInventoryChangeCause.UseItem,
                            $"clean_stop {stopReason}: {stopDetail}");
                        continue;
                    }

                    if (result is QaActionResult.Refused(var code, var detail))
                    {
                        failure = $"step {step.Id} refused {code}: {detail}";
                        RecordStepFailure(collector, ctx, step.Id, code, detail, snap, stuck: false);
                        if (supervisorHost is not null)
                            QaSupervisorBridge.ObserveStepFailure(
                                supervisorHost, ctx, snap, code, detail, runId, commitSha, time);
                        goto Finish;
                    }

                    if (result is QaActionResult.Timeout(var timeoutDetail))
                    {
                        string enriched = timeoutDetail.Contains("pos=(")
                            ? timeoutDetail
                            : $"{timeoutDetail}; {QaStepDiagnostics.DescribeFleet(stepTargets)}";
                        failure = $"step {step.Id} timeout: {enriched}";
                        RecordStepFailure(collector, ctx, step.Id, "timeout", enriched, snap, stuck: true);
                        if (supervisorHost is not null)
                            QaSupervisorBridge.ObserveStepFailure(
                                supervisorHost, ctx, snap, "timeout", enriched, runId, commitSha, time);
                        goto Finish;
                    }
                }
            }
        }
        catch (OperationCanceledException) when (wallClock.IsCancellationRequested && !ct.IsCancellationRequested)
        {
            failure = $"scenario wall clock {QaScenarioTiming.WallClockSeconds(scenario)}s exceeded";
        }
        catch (Exception ex)
        {
            failure = ex.Message;
        }
        finally
        {
            foreach (var client in clients)
            {
                try
                {
                    await client.DisposeAsync();
                }
                catch
                {
                    /* ignore */
                }
            }
        }

    Finish:
        if (failure is null && collector.Anomalies.Count > 0)
        {
            var first = collector.Anomalies[0];
            failure = $"{first.Invariant}/{first.ErrorCode}: {first.Summary}";
        }

        inventoryInvariant.SetLedgerViolations(
            QaServerValidator.ReadLedgerViolations(await metricsSampler.SampleZoneOnceAsync(ct)));
        if (options.LoginLogPath is not null || options.ZoneLogPath is not null)
        {
            var logFail = QaServerLogGate.Validate(
                new[] { options.LoginLogPath, options.ZoneLogPath }.Where(p => !string.IsNullOrWhiteSpace(p))!);
            if (logFail is not null)
                failure = failure is null ? logFail.Message : $"{failure}; {logFail.Message}";
        }

        await QaLifeReviewBridge.FlushAtRunEndAsync(
            lifeReviewHost, contexts, runId, commitSha, time, ct);

        if (supervisorHost is not null)
            await supervisorHost.DrainAsync(QaSupervisorHost.DefaultDrainBudget, ct);
        if (lifeReviewHost is not null)
            await lifeReviewHost.DrainAsync(QaLifeReviewHost.DefaultDrainBudget, ct);

        return BuildReport(
            scenario,
            runId,
            commitSha,
            started,
            accounts,
            collector,
            failure,
            supervisorHost: supervisorHost,
            lifeReviewHost: lifeReviewHost);
    }

    static bool StepApplies(QaScenarioStep step, QaBehaviorContext ctx) =>
        step.BotId is null || step.BotId == ctx.Bot.BotId;

    public static async Task WaitForSelfTrackedAsync(FineageBotClient client, CancellationToken ct)
    {
        DateTimeOffset deadline = DateTimeOffset.UtcNow.AddSeconds(12);
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            ulong self = client.ObservationLog.Tracker.SelfEntityValue;
            if (client.SelfObjectId != 0 && self != 0 && client.ObservationLog.Tracker.Entities.ContainsKey(self))
                return;
            await Task.Delay(50, ct);
        }

        throw new InvalidOperationException(
            $"bot {client.BotId}: enter world did not produce a tracked self entity within 12s");
    }

    public static void RecordStepFailure(
        QaAnomalyCollector collector,
        QaBehaviorContext ctx,
        string stepId,
        string code,
        string detail,
        QaWorldSnapshot snap,
        bool stuck)
    {
        collector.Add(
            new QaInvariantFinding("StepExecution", code, detail, ctx.Bot.BotId, stepId, null, stuck, DateTimeOffset.UtcNow),
            ctx.Channel.Trace,
            snap);
    }

    public static QaReport BuildReport(
        QaScenario scenario,
        string runId,
        string commitSha,
        DateTimeOffset started,
        List<string> accounts,
        QaAnomalyCollector collector,
        string? failure,
        QaPerfSummary? perf = null,
        QaZoneBaselineCheck? zoneBaseline = null,
        QaRunnerHealthSummary? runnerHealth = null,
        QaSupervisorHost? supervisorHost = null,
        QaLifeReviewHost? lifeReviewHost = null)
    {
        bool passed = failure is null && collector.Anomalies.Count == 0;
        if (perf is not null && !perf.GatesPassed && scenario.Soak)
            passed = false;
        if (zoneBaseline is { Passed: false })
            passed = false;
        if (runnerHealth is { Passed: false })
            passed = false;

        return new QaReport
        {
            Scenario = scenario.Name,
            Seed = scenario.Seed,
            RunId = runId,
            Commit = commitSha,
            StartedAt = started,
            EndedAt = DateTimeOffset.UtcNow,
            BotAccounts = accounts,
            Passed = passed,
            FailureSummary = failure,
            Anomalies = collector.Anomalies,
            SchemaVersion = scenario.Soak ? 3 : 2,
            InvariantSummary = new QaInvariantSummary(Checked: scenario.Soak ? 7 : 5, Failed: collector.Anomalies.Count),
            Perf = perf,
            ZoneBaseline = zoneBaseline,
            RunnerHealth = runnerHealth,
            Supervisor = supervisorHost is null
                ? null
                : new QaSupervisorRunSummary(
                    supervisorHost.DistinctFindingCount,
                    supervisorHost.MergedDuplicateCount,
                    supervisorHost.UnfinishedEvaluationCount,
                    supervisorHost.SuppressedExternalCallCount,
                    supervisorHost.CanceledInFlightCount,
                    supervisorHost.ExternalCallsStarted,
                    supervisorHost.ExternalCallsCompleted),
            LifeReview = lifeReviewHost is null
                ? null
                : new QaLifeReviewRunSummary(
                    lifeReviewHost.ReviewsWritten,
                    lifeReviewHost.SuspiciousReviews,
                    lifeReviewHost.UnfinishedEvaluationCount)
        };
    }
}