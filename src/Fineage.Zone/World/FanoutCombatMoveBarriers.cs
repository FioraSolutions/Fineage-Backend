using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>Per-participant <see cref="FanoutKind.MoveState"/> seal before combat visuals in <see cref="WorldFanoutBatch"/> (#1426 BE-5).</summary>
static class FanoutCombatMoveBarriers
{
    public static bool RequiresMoveStateBarrier(FanoutKind kind) => kind is FanoutKind.AttackState
        or FanoutKind.MagicSkillUse
        or FanoutKind.MagicSkillLaunched
        or FanoutKind.MagicSkillCanceled
        or FanoutKind.AttackStance;

    public static void CollectObjectIds(FanoutKind kind, in FanoutArgs args, List<int> objectIds)
    {
        switch (kind)
        {
            case FanoutKind.AttackState:
                {
                    var attack = (AttackMsg)args.Payload!;
                    Add(objectIds, attack.AttackerObjectId);
                    Add(objectIds, attack.TargetObjectId);
                    if (attack.SplashHits is { Length: > 0 } splash)
                    {
                        foreach (var row in splash)
                            Add(objectIds, row.TargetObjectId);
                    }
                    break;
                }
            case FanoutKind.MagicSkillUse:
                {
                    var cast = (MagicSkillUseMsg)args.Payload!;
                    Add(objectIds, cast.CasterObjectId);
                    Add(objectIds, cast.TargetObjectId);
                    break;
                }
            case FanoutKind.MagicSkillLaunched:
                {
                    var launched = (OutboxingWorldEventPublisher.LaunchedPayload)args.Payload!;
                    Add(objectIds, args.A);
                    foreach (int targetId in launched.Targets)
                        Add(objectIds, targetId);
                    foreach (SkillHitRow hit in launched.Hits)
                        Add(objectIds, hit.TargetObjectId);
                    break;
                }
            case FanoutKind.MagicSkillCanceled:
                Add(objectIds, args.A);
                break;
            case FanoutKind.AttackStance:
                Add(objectIds, args.A);
                break;
        }
    }

    static void Add(List<int> objectIds, int objectId)
    {
        if (objectId > 0 && !objectIds.Contains(objectId))
            objectIds.Add(objectId);
    }
}