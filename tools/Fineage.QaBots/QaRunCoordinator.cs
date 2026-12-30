using Fineage.LoadTest.Bot;
using Fineage.LoadTest.Metrics;
using Fineage.LoadTest.Models;
using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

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
        var started = DateTimeOffset.UtcNow;
        var collector = new QaAnomalyCollector();
        var inventoryInvariant = new InventoryPersistenceInvariant();
        var invariantRunner = QaInvariantRunner.CreateDefault(inventoryInvariant);
        string? failure = null;
        var accounts = new List<string>();
        var contexts = new List<QaBehaviorContext>();
        var clients = new List<FineageBotClient>();
        var metricsSampler = new ServerMetricsSampler();

        try
        {
            var env = QaServerValidator.ValidateEnvironment(scenario);
            if (!env.Ok)
            {
                failure = $"{env.FailureCode}: {env.Detail}";
                goto Finish;
            }

            string prefix = QaAccountPrefix.ForRun(
                scenario.AccountPrefix,
                runId,
                scenario.AppendRunIdToAccountPrefix);

            var loadScenario = new LoadScenario
            {
                Name = scenario.Name,
                BotCount = scenario.BotCount,
                RampUpSeconds = scenario.RampUpSeconds,
                DurationSeconds = scenario.DurationSeconds,
                SpawnX = scenario.SpawnX,
                SpawnY = scenario.SpawnY,
                SpawnZ = scenario.SpawnZ,
                ClassId = scenario.ClassId,
                Race = scenario.Race,
                AccountPrefix = prefix,
                Password = scenario.Password,
                LoginHost = scenario.LoginHost,
                LoginPort = scenario.LoginPort,
                ZonePort = scenario.ZonePort,
                ActionWeights = new Dictionary<string, double> { ["sit"] = 1 },
                TeleportToSpawnOnEnter = scenario.RequireLoadtestSpawnRelocate
            };

            for (int i = 0; i < scenario.BotCount; i++)
            {
                var profile = QaScenarioFleet.ResolveBot(scenario, i);
                var (sx, sy, sz) = QaScenarioFleet.HuntingSpawn(scenario, i);
                loadScenario.BotProfiles[i] = new QaBotSpawnProfile
                {
                    ClassId = profile.ClassId,
                    Race = profile.Race,
                    SpawnX = sx,
                    SpawnY = sy,
                    SpawnZ = sz
                };
            }

            var peers = new BotPeerDirectory();
            for (int i = 0; i < scenario.BotCount; i++)
            {
                var stats = new BotStats { BotId = i };
                clients.Add(new FineageBotClient(loadScenario, i, stats, peers));
            }

            foreach (var client in clients)
            {
                await client.ConnectAndEnterAsync(ct);
                await WaitForSelfTrackedAsync(client, ct);
                accounts.Add(client.Account);
                var trace = new QaTraceRingBuffer();
                var channel = new QaActionChannel(client, trace);
                var rng = new Random(scenario.Seed * 7919 + client.BotId * 31 + 17);
                var ctx = new QaBehaviorContext(scenario, client, channel, rng, new QaInventoryLedger())
                {
                    RunId = runId
                };
                contexts.Add(ctx);

                var snap = await channel.ObserveAsync(ct);
                var state = QaServerValidator.ValidateCharacterState(scenario, snap);
                if (!state.Ok)
                {
                    failure = $"{state.FailureCode}: {state.Detail}";
                    goto Finish;
                }

                ctx.Ledger.Note(QaInventoryChangeCause.Initial, "enter world");
            }

            foreach (var ctx in contexts)
                ctx.Fleet = contexts;

            foreach (var step in scenario.Steps)
            {
                ct.ThrowIfCancellationRequested();
                var behavior = QaBehaviorCatalog.Resolve(step.Behavior);
                var stepTargets = contexts.Where(c => StepApplies(step, c)).ToList();
                if (stepTargets.Count == 0)
                    continue;
                var tasks = stepTargets.Select(async ctx =>
                {
                    ctx.CurrentStepId = step.Id;
                    ctx.CurrentStep = step;
                    if (step.Behavior.StartsWith("clan_", StringComparison.OrdinalIgnoreCase)
                        || step.Behavior.StartsWith("party_", StringComparison.OrdinalIgnoreCase))
                    {
                        ctx.Ledger.Note(
                            QaInventoryChangeCause.UseItem,
                            $"social step {step.Id} ({step.Behavior})");
                    }

                    return (ctx, await behavior.ExecuteAsync(ctx, ct));
                });
                foreach (var finished in await Task.WhenAll(tasks))
                {
                    var (ctx, result) = finished;
                    var snap = await ctx.Channel.ObserveAsync(ct);
                    foreach (var finding in invariantRunner.CheckAll(ctx, snap))
                        collector.Add(finding, ctx.Channel.Trace, snap);

                    if (result is QaActionResult.Refused(var code, var detail))
                    {
                        failure = $"step {step.Id} refused {code}: {detail}";
                        RecordStepFailure(collector, ctx, step.Id, code, detail, snap, stuck: false);
                        goto Finish;
                    }

                    if (result is QaActionResult.Timeout(var timeoutDetail))
                    {
                        failure = $"step {step.Id} timeout: {timeoutDetail}";
                        RecordStepFailure(collector, ctx, step.Id, "timeout", timeoutDetail, snap, stuck: true);
                        goto Finish;
                    }
                }
            }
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
        if (options is not null)
        {
            var logFail = QaServerLogGate.Validate(
                new[] { options.LoginLogPath, options.ZoneLogPath }.Where(p => !string.IsNullOrWhiteSpace(p))!);
            if (logFail is not null)
                failure = failure is null ? logFail.Message : $"{failure}; {logFail.Message}";
        }

        return BuildReport(scenario, runId, commitSha, started, accounts, collector, failure);
    }

    static bool StepApplies(QaScenarioStep step, QaBehaviorContext ctx) =>
        step.BotId is null || step.BotId == ctx.Bot.BotId;

    static async Task WaitForSelfTrackedAsync(FineageBotClient client, CancellationToken ct)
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

    static void RecordStepFailure(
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

    static QaReport BuildReport(
        QaScenario scenario,
        string runId,
        string commitSha,
        DateTimeOffset started,
        List<string> accounts,
        QaAnomalyCollector collector,
        string? failure)
    {
        bool passed = failure is null && collector.Anomalies.Count == 0;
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
            SchemaVersion = 2,
            InvariantSummary = new QaInvariantSummary(Checked: 5, Failed: collector.Anomalies.Count)
        };
    }
}