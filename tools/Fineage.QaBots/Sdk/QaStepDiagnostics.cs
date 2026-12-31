using Fineage.LoadTest.Bot;
using Fineage.QaBots.Behaviors;

namespace Fineage.QaBots.Sdk;

/// <summary>Plain-text stall context for step timeouts (positions, target, last outbound action).</summary>
public static class QaStepDiagnostics
{
    public static string Describe(QaBehaviorContext ctx)
    {
        var snap = QaWorldProjector.Project(ctx.Bot);
        string pending = FormatPending(ctx.Channel.PendingCommands);
        string lastOut = FormatLastOutbound(ctx.Channel.Trace);
        string target = FormatAttackTarget(ctx);
        return
            $"bot {ctx.Bot.BotId} step={ctx.CurrentStepId} behavior={ctx.CurrentStep?.Behavior ?? "?"} " +
            $"pos=({snap.X},{snap.Y},{snap.Z}) hp={snap.CurHp}/{snap.MaxHp} inParty={snap.InParty} " +
            $"kills={ctx.Bot.ObservationLog.Tracker.KillsBySelf} {target} pending=[{pending}] lastOut={lastOut}";
    }

    public static string DescribeFleet(IEnumerable<QaBehaviorContext> fleet)
    {
        var parts = fleet.Select(Describe).ToArray();
        return parts.Length == 0 ? "no bots" : string.Join(" | ", parts);
    }

    static string FormatPending(IReadOnlyList<QaPendingCommand> pending)
    {
        if (pending.Count == 0)
            return "";
        return string.Join("; ", pending.TakeLast(3).Select(p => $"{p.Name}:{p.Detail}"));
    }

    static string FormatLastOutbound(QaTraceRingBuffer trace)
    {
        foreach (var entry in trace.Snapshot().Reverse())
        {
            if (entry.Direction != "out")
                continue;
            return $"{entry.Opcode} {entry.Detail}";
        }

        return "none";
    }

    static string FormatAttackTarget(QaBehaviorContext ctx)
    {
        int? template = ctx.CurrentStep?.FightNpcTemplateId ?? ctx.Scenario.FightNpcTemplateId;
        var log = ctx.Bot.ObservationLog;
        if (!log.TryPickAttackTarget(template, FightNpcBehavior.MeleePickRange, out int objectId))
            return $"target=none template={template?.ToString() ?? "any"}";

        if (!log.TryGetEntityPosition(objectId, out int tx, out int ty, out _))
            return $"targetObj={objectId} template={template} (no position)";

        var snap = QaWorldProjector.Project(ctx.Bot);
        int dist = Distance(snap.X, snap.Y, tx, ty);
        return $"targetObj={objectId} template={template} mobPos=({tx},{ty}) dist={dist}";
    }

    static int Distance(int x1, int y1, int x2, int y2)
    {
        long dx = x1 - x2;
        long dy = y1 - y2;
        return (int)Math.Sqrt(dx * dx + dy * dy);
    }
}