using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Motors;

/// <summary>Walk toward hunt anchors when combat targets are not in client AOI.</summary>
public static class QaHuntApproach
{
    public const int TargetPickRange = FightMotor.MeleePickRange;

    public static bool HasAttackTargetInRange(QaActionChannel channel, int? fightNpcTemplateId, int maxRange = TargetPickRange) =>
        channel.Motors.Protocol.TryPickAttackTarget(fightNpcTemplateId, maxRange, out int _);

    public static async Task<MoveResult> MoveTowardHuntAsync(
        QaBehaviorContext ctx,
        QaActionChannel channel,
        int? fightNpcTemplateId,
        CancellationToken ct)
    {
        QaWorldSnapshot snap = channel.Motors.Protocol.Observe();
        (int x, int y, int z) = ResolveApproachAnchor(ctx, snap, fightNpcTemplateId);
        return await channel.Motors.MoveToAsync(x, y, z, ct).ConfigureAwait(false);
    }

    public static (int X, int Y, int Z) ResolveApproachAnchor(
        QaBehaviorContext ctx,
        QaWorldSnapshot snap,
        int? fightNpcTemplateId)
    {
        if (fightNpcTemplateId is > 0 && QaNpcAnchorCatalog.TryGet(fightNpcTemplateId.Value, out int nx, out int ny, out int nz))
            return (nx, ny, nz);

        string? groundId = ctx.CurrentStep?.HuntingGroundId ?? ctx.Scenario.HuntingGroundId;
        var ground = HuntingGroundSelector.SelectForLevel(snap.Level, groundId);
        return (ground.HuntAnchorX, ground.HuntAnchorY, ground.HuntAnchorZ);
    }
}