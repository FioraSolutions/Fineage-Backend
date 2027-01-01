using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Invariants;
using Fineage.QaBots.Reporting;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorBridge
{
    public static void RefreshSignals(QaBehaviorContext ctx, TimeProvider time)
    {
        ctx.HighSignalTap.Refresh(ctx.Bot, ctx.HighSignal, time);
    }

    public static void ObserveDisplacementStall(
        QaSupervisorHost host,
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        IQaBehavior behavior,
        string runId,
        string commit,
        TimeProvider time)
    {
        if (host is null)
            return;

        var stallBudget = TimeSpan.FromSeconds(ctx.Scenario.ProgressStallSeconds);
        var signal = ctx.ActivityTracker.CheckSupervisorDisplacementStall(ctx, snapshot, behavior, stallBudget, time);
        if (signal is null)
            return;

        var trigger = new QaSupervisorTrigger(
            "displacement_stall",
            $"displacement {signal.DisplacementFromWindowStart} < 40 from window start for {stallBudget.TotalSeconds:0}s",
            signal.At);
        Enqueue(host, ctx, snapshot, trigger, runId, commit, oracle: null);
    }

    public static void ObserveDeathBurst(
        QaSupervisorHost host,
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        string runId,
        string commit,
        TimeProvider time)
    {
        if (host is null)
            return;

        int deaths = ctx.Bot.ObservationLog.Tracker.SelfDeaths;
        ctx.NoteSelfDeaths(deaths, time);
        if (ctx.RecentSelfDeathCount(TimeSpan.FromSeconds(120), time) < 3)
            return;

        var trigger = new QaSupervisorTrigger(
            "death_burst",
            $"at least 3 self deaths within 120s (total {deaths})",
            time.GetUtcNow());
        Enqueue(host, ctx, snapshot, trigger, runId, commit, oracle: null);
    }

    public static void ObserveInvariantFinding(
        QaSupervisorHost host,
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        QaInvariantFinding finding,
        string runId,
        string commit)
    {
        if (host is null)
            return;

        var trigger = new QaSupervisorTrigger(finding.ErrorCode, finding.Summary, finding.At);
        QaSupervisorOracleContext? oracle = finding.ErrorCode.Contains("acis_", StringComparison.OrdinalIgnoreCase)
            ? new QaSupervisorOracleContext(finding.Invariant, finding.Summary, finding.Summary)
            : null;
        if (finding.ErrorCode.Contains("acis_", StringComparison.OrdinalIgnoreCase))
            trigger = new QaSupervisorTrigger("oracle_mismatch", finding.Summary, finding.At);

        Enqueue(host, ctx, snapshot, trigger, runId, commit, oracle);
    }

    public static void ObserveStepFailure(
        QaSupervisorHost host,
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        string code,
        string detail,
        string runId,
        string commit,
        TimeProvider time)
    {
        if (host is null)
            return;

        QaSupervisorOracleContext? oracle = null;
        string triggerCode = code;
        if (code.Contains("acis_", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(code, "oracle_mismatch", StringComparison.OrdinalIgnoreCase))
        {
            triggerCode = "oracle_mismatch";
            oracle = new QaSupervisorOracleContext(ctx.CurrentStep?.Behavior ?? "", detail, detail);
        }

        var trigger = new QaSupervisorTrigger(triggerCode, detail, time.GetUtcNow());
        Enqueue(host, ctx, snapshot, trigger, runId, commit, oracle);
    }

    static void Enqueue(
        QaSupervisorHost host,
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        QaSupervisorTrigger trigger,
        string runId,
        string commit,
        QaSupervisorOracleContext? oracle)
    {
        var request = QaSupervisorSnapshotBuilder.BuildRequest(
            ctx,
            snapshot,
            trigger,
            runId,
            commit,
            ctx.Scenario.Name,
            ctx.Scenario.Seed,
            ctx.HighSignal,
            ctx.Channel.Trace,
            oracle);
        string dedup = QaSupervisorDedup.Key(trigger, ctx.Bot.BotId, ctx.CurrentStepId, snapshot);
        host.TryEnqueueDistinct(request, dedup);
    }
}