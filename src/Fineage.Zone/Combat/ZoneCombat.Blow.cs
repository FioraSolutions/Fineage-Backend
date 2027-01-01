using Fineage.Game;

namespace Fineage.Zone.Combat;

/// <summary>
/// Folded numbers for one Mobius blow skill (FatalBlow / Backstab + Lethal) against one target. Every value comes
/// from the resolved attacker/target pair, so a player and an NPC enter the same formula with different stats.
/// </summary>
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
    bool Lethalable,
    /// <summary>Mobius <c>PVP_PHYS_SKILL_DMG</c>; 1 outside PvP.</summary>
    double PvpBonus = 1d)
{
    /// <summary>Target mods for aCis <c>DAGGER_WPN_VULN</c> (<c>Formulas.calcBlowDamage</c>).</summary>
    public CombatStatMods TargetDefenceMods { get; init; } = CombatStatMods.None;
    /// <summary>Mobius <c>PVP_PHYS_SKILL_DEF</c>; 1 outside PvP.</summary>
    public double PvpDefenceMod { get; init; } = 1d;
    /// <summary>Target <c>DEFENCE_CRITICAL_DAMAGE</c> (<c>defCritDamage</c>).</summary>
    public double DefenceCritDamageMod { get; init; } = 1d;
    /// <summary>Target <c>DEFENCE_CRITICAL_DAMAGE_ADD</c>.</summary>
    public double DefenceCritDamageAdd { get; init; }
    /// <summary>Target <c>DEFENCE_CRITICAL_RATE</c> (<c>defCritRate</c>).</summary>
    public double DefenceCritRateMod { get; init; } = 1d;
    /// <summary>Target <c>DEFENCE_CRITICAL_RATE_ADD</c>.</summary>
    public double DefenceCritRateAdd { get; init; }
}

/// <param name="Evaded">calcPhysicalSkillEvasion fired.</param>
/// <param name="Landed">The FatalBlow / Backstab effect applied (calcSuccess true).</param>
/// <param name="Damage">HP removed by the blow itself (0 when it did not land).</param>
public readonly record struct BlowSkillResult(
    bool Evaded,
    bool Landed,
    int Damage,
    ZoneCombat.BlowOutcome Outcome,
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
            var blow = RollBlowDamage(rnd, new BlowDamageInput(
                i.Effect, i.PAtk, i.PDef, i.Power, i.Soulshot, i.Front, i.Behind, i.RandomPercent,
                i.CritDamageMod, i.WeaponTraitBonus, i.CritDamageAdd, i.ShieldRate, i.ShieldDef, i.PvpBonus)
            {
                TargetDefenceMods = i.TargetDefenceMods,
                DefenceMultiplier = i.PvpDefenceMod,
                DefenceCritDamageMod = i.DefenceCritDamageMod,
                DefenceCritDamageAdd = i.DefenceCritDamageAdd
            }, i.BaseCritRate, i.StrBonus, i.DefenceCritRateMod, i.DefenceCritRateAdd);
            damage = blow.Damage;
            outcome = blow.Critical ? BlowOutcome.Critical : BlowOutcome.Hit;
        }

        var lethal = RollLethal(rnd, i.FullLethal, i.HalfLethal, i.MagicLevel, i.TargetLevel,
            Math.Max(0, i.TargetHp - damage), i.Lethalable);
        return new BlowSkillResult(evaded, landed, damage, outcome, lethal);
    }
}
