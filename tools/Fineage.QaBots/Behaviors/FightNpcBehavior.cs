using Fineage.QaBots.Motors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

public sealed class FightNpcBehavior : IQaBehavior
{
    public const int MeleePickRange = 450;
    public const int EngageMoveRange = 140;

    public string Name => "fight";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        ctx.AutonomousState.ActiveActionLabel = "fight_npc";
        if (ctx.Channel is not QaActionChannel channel)
            return new QaActionResult.ConfigurationError(
                "motor_arbiter",
                "fight requires QaActionChannel with MotorArbiter");

        DateTimeOffset deadline = ctx.ActionDeadline
            ?? DateTimeOffset.UtcNow + TimeSpan.FromSeconds(Math.Min(45, ctx.Scenario.CommandTimeoutSeconds));
        int? fightTemplate = ctx.CurrentStep?.FightNpcTemplateId ?? ctx.Scenario.FightNpcTemplateId;
        while (DateTimeOffset.UtcNow < deadline)
        {
            ct.ThrowIfCancellationRequested();
            if (ctx.Bot.Stats.Disconnected)
                return new QaActionResult.Refused("disconnect", "zone session closed during fight step");

            int killsBefore = ctx.Bot.ObservationLog.Tracker.KillsBySelf;
            QaWorldSnapshot observe = await channel.ObserveAsync(ct);
            string? groundId = ctx.CurrentStep?.HuntingGroundId ?? ctx.Scenario.HuntingGroundId;
            var huntTarget = HuntingGroundSelector.ResolveHuntTarget(
                observe.X,
                observe.Y,
                observe.Z,
                observe.Level,
                groundId,
                channel.FailedMoveCoordinates,
                channel.Time,
                ctx.AutonomousState.PeaceZoneExit);
            int mobId = fightTemplate ?? huntTarget.MobTemplateId;
            var approachAnchor = QaHuntApproach.ResolveApproachAnchor(ctx, observe, mobId);
            var huntContext = new QaHuntSliceContext(huntTarget.Ground, observe.Level, mobId, approachAnchor);
            var hunt = await channel.Motors.HuntOnceAsync(huntContext, ct);
            var result = hunt.ToActionResult();
            if (result is QaActionResult.Refused or QaActionResult.ConfigurationError)
                return result;

            if (ctx.Bot.ObservationLog.Tracker.KillsBySelf > killsBefore)
            {
                ctx.ProgressCounter++;
                ctx.Ledger.Note(QaInventoryChangeCause.Loot, "kill completed");
                return new QaActionResult.Ok("npc kill confirmed");
            }

            if (result is QaActionResult.Ok)
            {
                await Task.Delay(400, ct);
                continue;
            }

            if (!QaHuntApproach.HasAttackTargetInRange(channel, mobId))
            {
                ctx.AutonomousState.ActiveActionLabel = "hunt_approach";
                await QaHuntApproach.MoveTowardHuntAsync(ctx, channel, mobId, ct).ConfigureAwait(false);
            }

            await Task.Delay(500, ct);
        }

        return new QaActionResult.Timeout("fight step did not score a kill before scenario duration");
    }
}