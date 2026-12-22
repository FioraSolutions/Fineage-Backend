using Fineage.Protocol;
using Fineage.Zone.Rewards;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius over-hit on <c>Attackable</c>: <c>Player.callSkill</c> arms with <c>overhitEnabled(true)</c>
/// (<c>L2Character.java:5890</c>), <c>setOverhitValues</c> records excess damage on the killing hit
/// (<c>Attackable.java:1237</c>), and <c>calculateRewards</c> adds <c>calculateOverhitExp</c> for the over-hit player
/// (<c>Attackable.java:507-512</c>, party pool <c>:618-624</c>).
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>SystemMessageId.OVER_HIT</c> (over-hit strike landed).</summary>
    internal const int OverHitMessageId = 361;

    /// <summary>Mobius <c>Attackable.overhitEnabled(true)</c> when <c>skill.isOverhit()</c> targets an attackable.</summary>
    void ArmOverhit(ZoneEntity npc)
    {
        if (npc.Kind != ZoneEntityKind.Npc)
            return;
        (npc.Aggro ??= new ZoneNpcAggroPayload()).OverhitArmed = true;
    }

    /// <summary>
    /// Mobius <c>Attackable.setOverhitValues(attacker, damage)</c> with <paramref name="damage"/> the rolled hit before HP
    /// is reduced; uses current HP to compute excess.
    /// </summary>
    void TrySetOverhitValues(ZoneEntity npc, ZoneEntity attacker, int damage)
    {
        if (npc.Kind != ZoneEntityKind.Npc || damage <= 0)
            return;
        var aggro = npc.Aggro;
        if (aggro is not { OverhitArmed: true })
            return;
        if (aggro.OverhitDamage > 0 && aggro.OverhitAttackerObjectId > 0)
            return;

        double overhitDmg = -(npc.CurHp - damage);
        if (overhitDmg < 0)
        {
            ClearOverhit(npc);
            return;
        }

        aggro.OverhitArmed = false;
        aggro.OverhitDamage = overhitDmg;
        aggro.OverhitAttackerObjectId = attacker.ObjectId;
    }

    void ClearOverhit(ZoneEntity npc)
    {
        if (npc.Aggro is not { } aggro)
            return;
        aggro.OverhitArmed = false;
        aggro.OverhitDamage = 0;
        aggro.OverhitAttackerObjectId = 0;
    }

    bool TryOverhitBonus(ZoneEntity npc, ZoneEntity recipient, double penalizedBaseExp, out long bonusExp)
    {
        bonusExp = 0;
        if (npc.Aggro is not { } aggro || aggro.OverhitAttackerObjectId <= 0 || aggro.OverhitDamage <= 0)
            return false;
        if (!_byId.TryGetValue(aggro.OverhitAttackerObjectId, out var hitter))
            return false;
        if (CreditOf(hitter).ObjectId != recipient.ObjectId)
            return false;

        bonusExp = OverhitRewardFormula.BonusExp((long)Math.Round(penalizedBaseExp, MidpointRounding.AwayFromZero),
            aggro.OverhitDamage, npc.MaxHp);
        return bonusExp > 0;
    }

    void FanoutOverHitNotice(ZoneSession? session)
    {
        if (NetBridge == null || session == null)
            return;
        int[] self = [session.ObjectId];
        NetBridge.FanoutSystemMessage(self, new SystemMessageMsg
        {
            Id = OverHitMessageId,
            Text = "Over-hit!",
            Params = []
        });
    }
}