using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Supervisor;

public static class QaSupervisorSnapshotBuilder
{
    public static QaSupervisorSnapshot Build(QaBehaviorContext ctx, QaWorldSnapshot snapshot)
    {
        var tracker = ctx.Bot.ObservationLog.Tracker;
        return new QaSupervisorSnapshot(
            snapshot.Level,
            snapshot.ClassId,
            snapshot.X,
            snapshot.Y,
            snapshot.Z,
            snapshot.CurHp,
            snapshot.MaxHp,
            snapshot.CurMp,
            snapshot.MaxMp,
            snapshot.Inventory.Adena,
            snapshot.InParty,
            snapshot.ClanId,
            tracker.SelfDeaths,
            tracker.KillsBySelf);
    }

    public static QaSupervisorAnomalyRequest BuildRequest(
        QaBehaviorContext ctx,
        QaWorldSnapshot snapshot,
        QaSupervisorTrigger trigger,
        string runId,
        string commit,
        string scenario,
        int seed,
        QaHighSignalRingBuffer highSignal,
        QaTraceRingBuffer protocolTrace,
        QaSupervisorOracleContext? oracle = null) =>
        new()
        {
            RunId = runId,
            Commit = commit,
            Scenario = scenario,
            Seed = seed,
            BotId = ctx.Bot.BotId,
            Trigger = trigger,
            StepId = ctx.CurrentStepId,
            Behavior = ctx.CurrentStep?.Behavior,
            Snapshot = Build(ctx, snapshot),
            HighSignalEvents = highSignal.Snapshot(),
            ProtocolTrace = protocolTrace.Snapshot(),
            Oracle = oracle
        };
}