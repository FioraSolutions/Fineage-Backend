namespace Fineage.Zone.Combat;

/// <summary>Folded numbers for one Mobius blow skill (FatalBlow / Backstab + Lethal) against one target.</summary>
public readonly record struct BlowSkillInput(
    BlowEffect Effect,
    int BlowChance,
    double DexBonus,
    double BlowRateMod,
    bool Front,
    bool Behind,
    double PSkillEvasion,
    double PAtk,
    double PDef,
    double Power,
    bool Soulshot,
    int RandomPercent,
    int BaseCritRate,
    double StrBonus,
    double ShieldRate,
    int ShieldDef,
    double CritDamageMod,
    double WeaponTraitBonus,
    double CritDamageAdd,
    int FullLethal,
    int HalfLethal,
    int MagicLevel,
    int TargetLevel,
    int TargetHp,
    bool Lethalable);

/// <param name="Evaded">calcPhysicalSkillEvasion fired.</param>
/// <param name="Landed">The FatalBlow / Backstab effect applied (calcSuccess true).</param>
/// <param name="Damage">HP removed by the blow itself (0 when it did not land).</param>
/// <param name="LethalExtra">Extra HP removed by the Lethal effect after the blow.</param>
public readonly record struct BlowSkillResult(
    bool Evaded,
    bool Landed,
    int Damage,
    ZoneCombat.BlowOutcome Outcome,
    int LethalExtra,
    ZoneCombat.LethalOutcome Lethal);

public static partial class ZoneCombat
{
    /// <summary>
    /// One blow skill cast in Mobius effect order (<c>Skill.applyEffectScope</c>). Each instant effect decides on its
    /// own <c>calcSuccess</c>: FatalBlow = no physical-skill evasion and <c>calcBlowSuccess</c>; Backstab additionally
    /// refuses a frontal attack. The Lethal effect keeps the default <c>calcSuccess</c> (true), so it rolls against the
    /// HP left after the blow even when the blow did not land.
    /// </summary>
    public static BlowSkillResult RollBlowSkill(Random rnd, in BlowSkillInput i)
    {
        bool landed = !(i.Effect == BlowEffect.Backstab && i.Front);
        bool evaded = false;
        if (landed && RollPhysicalSkillEvasion(rnd, i.PSkillEvasion))
        {
            evaded = true;
            landed = false;
        }
        if (landed && !RollBlowSuccess(rnd, i.BlowChance, i.DexBonus, i.Front, i.Behind, i.BlowRateMod))
            landed = false;

        int damage = 0;
        var outcome = BlowOutcome.Failed;
        if (landed)
        {
            (damage, outcome) = RollBlowDamage(rnd, i.Effect, i.PAtk, i.PDef, i.Power, i.Soulshot, i.Front, i.Behind,
                i.RandomPercent, i.BaseCritRate, i.StrBonus, i.ShieldRate, i.ShieldDef, i.CritDamageMod,
                i.WeaponTraitBonus, i.CritDamageAdd);
        }

        var (extra, lethal) = RollLethal(rnd, i.FullLethal, i.HalfLethal, i.MagicLevel, i.TargetLevel,
            Math.Max(0, i.TargetHp - damage), i.Lethalable);
        return new BlowSkillResult(evaded, landed, damage, outcome, extra, lethal);
    }
}
