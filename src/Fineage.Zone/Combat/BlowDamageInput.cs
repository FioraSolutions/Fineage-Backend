namespace Fineage.Zone.Combat;

/// <summary>
/// Everything Mobius <c>Formulas.calcBlowDamage</c> / <c>calcBackstabDamage</c> reads for one attacker/target pair.
/// The two formulae differ only in where the soulshot boost sits, so <see cref="Effect"/> selects the term.
/// </summary>
/// <param name="Defence">Target <c>getPDef(attacker)</c> before the shield add.</param>
/// <param name="DefenceMultiplier">
/// <c>PVP_PHYS_SKILL_DEF</c>: Mobius multiplies the defence after <c>calcShldUse</c> added <c>shldDef</c>, so it
/// cannot be folded into <paramref name="Defence"/>.
/// </param>
using Fineage.Game;

public readonly record struct BlowDamageInput(
    BlowEffect Effect,
    double PAtk,
    double Defence,
    double Power,
    bool Soulshot,
    bool Front,
    bool Behind,
    int RandomPercent,
    double CritDamageMod,
    double WeaponTraitBonus,
    double CritDamageAdd,
    double ShieldRate = 0d,
    int ShieldDef = 0,
    double PvpBonus = 1d)
{
    /// <summary>Target stat funcs for aCis <c>DAGGER_WPN_VULN</c> on blow damage.</summary>
    public CombatStatMods? TargetDefenceMods { get; init; }
    public double DefenceMultiplier { get; init; } = 1d;
    public double DefenceCritDamageMod { get; init; } = 1d;
    public double DefenceCritDamageAdd { get; init; }
}

public readonly record struct BlowDamageResult(int Damage, bool Critical);
