using Fineage.Game;

namespace Fineage.Zone.Combat;

/// <summary>
/// Pinned aCis <c>Formulas.calcBlowDamage</c> inputs for one attacker/target pair.
/// </summary>
/// <param name="Defence">Target <c>getPDef(attacker)</c> before shield add.</param>
/// <param name="DefenceMultiplier"><c>PVP_PHYS_SKILL_DEF</c> after shield add.</param>
public readonly record struct BlowDamageInput(
    double Power,
    float SsBoost,
    bool Soulshot,
    double CritDamageMod,
    double CritDamageAdd,
    CombatStatMods TargetDefenceMods,
    double Defence,
    double DefenceMultiplier,
    int RandomPercent,
    double ShieldRate,
    int ShieldDef,
    double PvpBonus = 1d);

public readonly record struct BlowDamageResult(int Damage, bool Critical);