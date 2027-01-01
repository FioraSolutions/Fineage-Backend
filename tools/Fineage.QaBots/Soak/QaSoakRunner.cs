using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Diagnostics;
using Fineage.LoadTest.Metrics;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Metrics;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;
using Fineage.QaBots.Supervisor;
using Fineage.QaBots.Supervisor.LifeReview;

namespace Fineage.QaBots.Soak;

public sealed class QaSoakRunner
{
    public async Task<QaRunResult> RunAsync(
        QaScenario scenario,
        string runId,
        string commitSha,
        DateTimeOffset started,
        QaRunOptions options,
        CancellationToken ct)
    {
        var collector = new QaAnomalyCollector();
        var inventoryInvariant = new InventoryPersistenceInvariant();
        var soakProgress = new SoakProgressInvariant();
        var invariantRunner = new QaInvariantRunner(
            new VitalsAndPositionInvariant(),
            new RequestResponseInvariant(),
            soakProgress,
            new RejectStormInvariant(),
            inventoryInvariant);
        var accounts = new List<string>();
        var contexts = new List<QaBehaviorContext>();
        var clients = new List<FineageBotClient>();
        var metricsSampler = new ServerMetricsSampler();
        var processSampler = new ProcessMetricsSampler();
        string? failure = null;
        List<PrometheusSample> promSamples = [];
        string? peakMetricsText = null;
        QaZoneWorkloadGauges? preGauges = null;
        long? preZoneRss = null;
        QaZoneWorkloadGauges? postGauges = null;
        long? postZoneRss = null;
        QaPerfSummary? perf = null;
        QaRunnerHealthSummary? runnerHealth = null;
        int disconnectCount = 0;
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

        using var hostPauses = HostPauseDetector.Start();
        await using var overload = new QaRunnerOverloadMonitor(scenario.RunnerOverloadLagMs);
        overload.Start();

        int soakSeconds = scenario.EffectiveSoakDurationSeconds();
        var soakDuration = TimeSpan.FromSeconds(soakSeconds);
        var sampleInterval = TimeSpan.FromSeconds(Math.Max(5, scenario.MetricsSampleIntervalSeconds));
        DateTimeOffset soakEnd = default;

        try
        {
            var env = QaServerValidator.ValidateEnvironment(scenario);
            if (!env.Ok)
            {
                failure = $"{env.FailureCode}: {env.Detail}";
                goto Finish;
            }

            string? preRaw = await metricsSampler.FetchZoneRawOnceAsync(ct);
            var preSample = preRaw is null ? null : PrometheusParser.Parse(preRaw);
            preGauges = QaZoneGaugeReader.Read(preSample, preRaw);
            preZoneRss = SampleZoneRss(processSampler, options.ZonePid);

            var (loadScenario, peers) = QaFleetBootstrap.BuildLoadScenario(scenario, runId);
            var gatekeepers = QaFleetBootstrap.ResolveGatekeepers(loadScenario);
            for (int i = 0; i < scenario.BotCount; i++)
            {
                var stats = new BotStats { BotId = i };
                clients.Add(new FineageBotClient(loadScenario, i, stats, peers, gatekeepers));
            }

            double rampDelayMs = scenario.BotCount <= 1
                ? 0
                : scenario.RampUpSeconds * 1000.0 / scenario.BotCount;
            for (int i = 0; i < clients.Count; i++)
            {
                if (rampDelayMs > 0 && i > 0)
                    await Task.Delay(TimeSpan.FromMilliseconds(rampDelayMs), ct);
                var client = clients[i];
                await client.ConnectAndEnterAsync(ct);
                await QaRunCoordinator.WaitForSelfTrackedAsync(client, ct);
                accounts.Add(client.Account);
                var trace = new QaTraceRingBuffer();
                var channel = new QaActionChannel(client, trace);
                var rng = new Random(scenario.Seed * 7919 + client.BotId * 31 + 17);
                var ctx = new QaBehaviorContext(scenario, client, channel, rng, new QaInventoryLedger(), lifeReviewInterval)
                {
                    RunTime = time
                };
                contexts.Add(ctx);
                var snap = await channel.ObserveAsync(ct);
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
                    failure = $"{spawn.FailureCode}: {spawn.Detail}";
                    goto Finish;
                }

                ctx.Ledger.Note(QaInventoryChangeCause.Initial, "enter world");
            }

            soakEnd = DateTimeOffset.UtcNow + soakDuration;
            var metricsTask = Task.Run(async () =>
            {
                var samples = await metricsSampler.SampleZoneDuringAsync(sampleInterval, soakDuration, ct);
                lock (promSamples)
                {
                    promSamples.AddRange(samples);
                    peakMetricsText = metricsSampler.RawScrapes.LastOrDefault();
                }
            }, ct);

            while (DateTimeOffset.UtcNow < soakEnd)
            {
                ct.ThrowIfCancellationRequested();
                foreach (var step in scenario.Steps)
                {
                    if (DateTimeOffset.UtcNow >= soakEnd)
                        break;
                    var behavior = QaBehaviorCatalog.Resolve(step.Behavior);
                    foreach (var ctx in contexts)
                    {
                        ctx.CurrentStepId = step.Id;
                        ctx.CurrentStep = step;
                        ctx.HighSignal.Record("behavior", step.Behavior, "start", time.GetUtcNow());
                        var result = await behavior.ExecuteAsync(ctx, ct);
                        var snap = await ctx.Channel.ObserveAsync(ct);
                        QaSupervisorBridge.RefreshSignals(ctx, time);
                        ctx.HighSignal.Record(
                            "behavior",
                            step.Behavior,
                            result is QaActionResult.Ok ? "ok" : "failed",
                            time.GetUtcNow());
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

                        foreach (var finding in DisconnectInvariant.CheckFleet([ctx], DateTimeOffset.UtcNow))
                            collector.Add(finding, ctx.Channel.Trace, snap);

                        if (result is QaActionResult.Refused(var code, var detail))
                        {
                            failure = $"step {step.Id} refused {code}: {detail}";
                            QaRunCoordinator.RecordStepFailure(collector, ctx, step.Id, code, detail, snap, stuck: false);
                            if (supervisorHost is not null)
                                QaSupervisorBridge.ObserveStepFailure(
                                    supervisorHost, ctx, snap, code, detail, runId, commitSha, time);
                            goto Finish;
                        }

                        if (result is QaActionResult.Timeout(var timeoutDetail))
                        {
                            failure = $"step {step.Id} timeout: {timeoutDetail}";
                            QaRunCoordinator.RecordStepFailure(collector, ctx, step.Id, "timeout", timeoutDetail, snap, stuck: true);
                            if (supervisorHost is not null)
                                QaSupervisorBridge.ObserveStepFailure(
                                    supervisorHost, ctx, snap, "timeout", timeoutDetail, runId, commitSha, time);
                            goto Finish;
                        }
                    }
                }
            }

            try
            {
                await metricsTask;
            }
            catch (OperationCanceledException)
            {
                /* expected on early failure */
            }

            disconnectCount = clients.Count(c => c.Stats.Disconnected);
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

        if (failure is null)
        {
            await Task.Delay(TimeSpan.FromSeconds(scenario.BaselineSettleSeconds), ct);
            string? postRaw = await metricsSampler.FetchZoneRawOnceAsync(ct);
            var postSample = postRaw is null ? null : PrometheusParser.Parse(postRaw);
            postGauges = QaZoneGaugeReader.Read(postSample, postRaw);
            postZoneRss = SampleZoneRss(processSampler, options.ZonePid);
        }

        var overloadResult = overload.Finish();
        runnerHealth = new QaRunnerHealthSummary
        {
            MaxSchedulerLagMs = overloadResult.MaxLagMs,
            RunnerRssBytesMax = overloadResult.MaxRss,
            HostPauseCount = hostPauses.Pauses.Count,
            Passed = overloadResult.Ok && hostPauses.Pauses.Count == 0,
            FailureDetail = overloadResult.Detail ??
                            (hostPauses.Pauses.Count > 0 ? "host pause detected during soak" : null)
        };
        if (!runnerHealth.Passed && failure is null)
            failure = runnerHealth.FailureDetail;

    Finish:
        lock (promSamples)
        {
            perf = QaPerfGateEvaluator.Evaluate(
                scenario.PerfGateScenarioName,
                scenario.EffectiveSoakDurationSeconds(),
                promSamples,
                peakMetricsText,
                disconnectCount,
                options.RequirePerfGates);
        }

        if (preGauges is not null && postGauges is not null)
        {
            if (!QaZoneGaugeReader.BaselinesMatch(preGauges, postGauges, preZoneRss, postZoneRss, out string? baselineDetail))
            {
                collector.Add(
                    new QaInvariantFinding(
                        "ZoneBaseline",
                        "post_logout_baseline",
                        baselineDetail ?? "post-logout gauges did not return near pre-soak baseline",
                        -1,
                        "baseline",
                        null,
                        Stuck: false,
                        DateTimeOffset.UtcNow),
                    new QaTraceRingBuffer(),
                    EmptySnapshot());
                failure = failure is null ? baselineDetail : $"{failure}; {baselineDetail}";
            }
        }

        inventoryInvariant.SetLedgerViolations(
            QaServerValidator.ReadLedgerViolations(await metricsSampler.SampleZoneOnceAsync(ct)));

        if (perf is not null && options.RequirePerfGates && !perf.GatesPassed && failure is null)
        {
            failure = perf.PerfFailureMayBeIssue1576
                ? $"perf gates failed (see #1576): {SummarizeFailedGates(perf)}"
                : $"perf gates failed: {SummarizeFailedGates(perf)}";
        }

        if (options.LoginLogPath is not null || options.ZoneLogPath is not null)
        {
            var logFail = QaServerLogGate.Validate(
                new[] { options.LoginLogPath, options.ZoneLogPath }.Where(p => !string.IsNullOrWhiteSpace(p))!);
            if (logFail is not null)
                failure = failure is null ? logFail.Message : $"{failure}; {logFail.Message}";
        }

        var baseline = preGauges is null || postGauges is null
            ? null
            : new QaZoneBaselineCheck
            {
                PreSoak = preGauges,
                PostLogout = postGauges,
                ZoneRssBytesPre = preZoneRss,
                ZoneRssBytesPost = postZoneRss,
                Passed = failure is null || !failure.Contains("post_logout", StringComparison.OrdinalIgnoreCase)
            };

        await QaLifeReviewBridge.FlushAtRunEndAsync(
            lifeReviewHost, contexts, runId, commitSha, time, ct);

        if (supervisorHost is not null)
            await supervisorHost.DrainAsync(QaSupervisorHost.DefaultDrainBudget, ct);
        if (lifeReviewHost is not null)
            await lifeReviewHost.DrainAsync(QaLifeReviewHost.DefaultDrainBudget, ct);

        return new QaRunResult(
            QaRunCoordinator.BuildReport(
                scenario,
                runId,
                commitSha,
                started,
                accounts,
                collector,
                failure,
                perf,
                baseline,
                runnerHealth,
                supervisorHost,
                lifeReviewHost),
            failure);
    }

    static long? SampleZoneRss(ProcessMetricsSampler sampler, int? zonePid) =>
        zonePid is int pid and > 0 ? sampler.SamplePid(pid)?.RssBytes : null;

    static string SummarizeFailedGates(QaPerfSummary perf) =>
        string.Join("; ", perf.GateVerdicts.Where(v => !v.Passed).Select(v => v.Gate));

    static QaWorldSnapshot EmptySnapshot() =>
        new(
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0,
            0L,
            0,
            false,
            null,
            new QaEquippedSnapshot([], [], 0, 0),
            [],
            DateTimeOffset.UtcNow);
}

public sealed record QaRunResult(QaReport Report, string? Failure);