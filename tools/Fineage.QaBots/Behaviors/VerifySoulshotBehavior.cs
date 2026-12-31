using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Behaviors;

/// <summary>Enable auto soulshot, kill one mob, and verify the shot stack decreases.</summary>
public sealed class VerifySoulshotBehavior : IQaBehavior
{
    public string Name => "verify_soulshot";

    public async Task<QaActionResult> ExecuteAsync(QaBehaviorContext ctx, CancellationToken ct)
    {
        int shotItemId = ctx.CurrentStep?.ShotItemId ?? 1835;
        var channel = ctx.Channel as QaActionChannel
            ?? throw new InvalidOperationException("verify_soulshot requires QaActionChannel");

        var enable = await channel.EnableAutoSoulshotAsync(shotItemId, enable: true, ctx.CommandBudget, ct);
        if (enable is not QaActionResult.Ok)
            return enable;

        int? fightTemplate = ctx.CurrentStep?.FightNpcTemplateId ?? ctx.Scenario.FightNpcTemplateId;
        var (targetWait, target) = await QaObservationWaits.WaitForAttackTargetAsync(
            ctx.Bot,
            fightTemplate,
            FightNpcBehavior.MeleePickRange,
            ctx.CommandBudget,
            ct);
        if (targetWait is not QaActionResult.Ok)
            return targetWait;

        var verify = await channel.VerifyShotConsumptionAsync(shotItemId, target, ctx.CommandBudget, ct);
        if (verify is QaActionResult.Ok)
            ctx.ProgressCounter++;
        return verify;
    }
}