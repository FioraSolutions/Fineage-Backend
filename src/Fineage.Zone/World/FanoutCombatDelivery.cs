namespace Fineage.Zone.World;

/// <summary>
/// BE-6 (#1426): player-owned combat/target fan-out gets a reliable copy for the actor and droppable copies for bystanders;
/// <see cref="FanoutKind.MagicSkillCanceled"/> is always reliable for every recipient.
/// </summary>
internal static class FanoutCombatDelivery
{
    public static bool IsAlwaysReliable(FanoutKind kind) => kind == FanoutKind.MagicSkillCanceled;

    public static bool IsPlayerOwnedReliableKind(FanoutKind kind) => kind is FanoutKind.TargetSelected
        or FanoutKind.TargetUnselected
        or FanoutKind.MagicSkillUse
        or FanoutKind.MagicSkillLaunched
        or FanoutKind.AttackState
        or FanoutKind.AttackStance;

    public static int ActorObjectId(FanoutKind kind, in FanoutArgs args) => kind switch
    {
        FanoutKind.TargetSelected => args.C,
        FanoutKind.TargetUnselected => args.B,
        FanoutKind.MagicSkillUse => ((Fineage.Protocol.MagicSkillUseMsg)args.Payload!).CasterObjectId,
        FanoutKind.MagicSkillLaunched => args.A,
        FanoutKind.AttackState => ((Fineage.Protocol.AttackMsg)args.Payload!).AttackerObjectId,
        FanoutKind.AttackStance => args.A,
        FanoutKind.MagicSkillCanceled => args.A,
        _ => 0
    };

    /// <summary>Splits <paramref name="watchers"/> into the actor alone and everyone else (either may be empty).</summary>
    public static void Partition(IReadOnlyList<int> watchers, int actorObjectId, List<int> self, List<int> bystanders)
    {
        self.Clear();
        bystanders.Clear();
        for (int i = 0; i < watchers.Count; i++)
        {
            int id = watchers[i];
            if (id == actorObjectId)
                self.Add(id);
            else
                bystanders.Add(id);
        }
    }

    /// <summary>True when losing this fan-out kind to a send error should disconnect recipients (unrecoverable state).</summary>
    public static bool DisconnectRecipientsOnSendFailure(FanoutKind kind) => kind switch
    {
        FanoutKind.EntityDespawn or FanoutKind.Die or FanoutKind.InventoryUpdate or FanoutKind.ItemList
            or FanoutKind.DropItem or FanoutKind.GetItem or FanoutKind.Revive => true,
        FanoutKind.Prepared => true,
        _ => false
    };
}