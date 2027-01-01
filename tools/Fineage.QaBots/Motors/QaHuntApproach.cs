using Fineage.QaBots.Behaviors;
using Fineage.QaBots.Oracle;
using Fineage.QaBots.Scenarios;
using Fineage.QaBots.Sdk;

namespace Fineage.QaBots.Motors;

/// <summary>Walk toward hunt anchors when combat targets are not in client AOI.</summary>
public static class QaHuntApproach
{
    public const int TargetPickRange = FightMotor.MeleePickRange;
    public const int MaxNpcAnchorApproach2d = 8_000;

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
        string? groundId = ctx.CurrentStep?.HuntingGroundId
            ?? ctx.Scenario.HuntingGroundId;
        QaFailedMoveCoordinateIgnore? failedMoves = ctx.Channel is QaActionChannel qaChannel
            ? qaChannel.FailedMoveCoordinates
            : null;
        TimeProvider? time = ctx.Channel is QaActionChannel qaTime ? qaTime.Time : null;
        ResolvedHuntTarget hunt = HuntingGroundSelector.ResolveHuntTarget(
            snap.X,
            snap.Y,
            snap.Z,
            snap.Level,
            groundId,
            failedMoves,
            time);

        int anchorX = hunt.AnchorX;
        int anchorY = hunt.AnchorY;
        int anchorZ = hunt.AnchorZ;

        if (fightNpcTemplateId is > 0
            && QaNpcAnchorCatalog.TryGet(fightNpcTemplateId.Value, out int nx, out int ny, out int nz)
            && MotorGeometry.Distance2d(snap.X, snap.Y, nx, ny) <= MaxNpcAnchorApproach2d
            && MotorGeometry.Distance2d(snap.X, snap.Y, nx, ny)
            < MotorGeometry.Distance2d(snap.X, snap.Y, anchorX, anchorY))
        {
            anchorX = nx;
            anchorY = ny;
            anchorZ = nz;
        }

        return (anchorX, anchorY, anchorZ);
    }
}