namespace Fineage.Game;

/// <summary>
/// Mobius base combat formulas after template / henna / gear+enchant and before buff/passive SET→MUL→ADD.
/// Kept pure so Zone orchestration and unit tests share one SoT without Calculator big-bang.
/// </summary>
public static class PlayerCombatFormulas
{
    /// <summary>Mobius levelMod = (level + 89) / 100.</summary>
    public static double LevelMod(int level) => PlayerGearBases.LevelMod(level);

    /// <summary>Mobius <c>FuncPAtkMod</c> / <c>CreatureStat.getPAtk</c>: stays a double through <c>calcPhysDam</c>.</summary>
    public static double PhysicalAttack(double gearPAtk, double strBonus, double levelMod) =>
        gearPAtk * strBonus * levelMod;

    /// <summary>Mobius <c>FuncMAtkMod</c> / <c>CreatureStat.getMAtk</c>: stays a double through <c>calcMagicDam</c>.</summary>
    public static double MagicalAttack(double gearMAtk, double intBonus, double levelMod) =>
        gearMAtk * intBonus * intBonus * levelMod * levelMod;

    /// <summary>Mobius <c>FuncPDefMod</c> / <c>CreatureStat.getPDef</c>: stays a double through <c>calcPhysDam</c>.</summary>
    public static double PhysicalDefence(double gearPDef, double levelMod) =>
        Math.Max(1d, gearPDef * levelMod);

    /// <summary>Mobius <c>FuncMDefMod</c> / <c>CreatureStat.getMDef</c>: stays a double through <c>calcMagicDam</c>.</summary>
    public static double MagicalDefence(double gearMDef, double menBonus, double levelMod) =>
        Math.Max(1d, gearMDef * menBonus * levelMod);

    /// <summary>Mobius <c>FuncPAtkSpeed</c> / <c>CreatureStat.getPAtkSpd</c>: stays a double through <c>calculateTimeBetweenAttacks</c>.</summary>
    public static double PhysicalAttackSpeed(double gearPAtkSpd, double dexBonus) =>
        Math.Max(1d, gearPAtkSpd * dexBonus);

    /// <summary>Mobius <c>FuncMAtkSpeed</c> / <c>CreatureStat.getMAtkSpd</c>: stays a double.</summary>
    public static double MagicalAttackSpeed(double templateMAtkSpd, double witBonus) =>
        Math.Max(1d, templateMAtkSpd * witBonus);

    /// <summary>
    /// Mobius <c>FuncAtkAccuracy</c> with base 0: <c>√DEX · 6 + level</c>, +<c>level − 76</c> above 77, +<c>level − 69</c> above 69.
    /// Unrounded: <c>CreatureStat.getAccuracy</c> rounds once after the whole fold, so the caller folds buff mods first.
    /// </summary>
    public static double Accuracy(int dex, int level)
    {
        int lv = Math.Max(1, level);
        double value = Math.Sqrt(Math.Max(0, dex)) * 6 + lv;
        if (lv > 77)
            value += lv - 76;
        if (lv > 69)
            value += lv - 69;
        return value;
    }

    /// <summary>
    /// Mobius <c>FuncAtkCritical</c> then <c>CreatureStat.getCriticalHit</c>:
    /// <c>min(gear * DEX.bonus * 10, MAX_PCRIT_RATE)</c> rounded with <c>(int)(val + .5)</c>.
    /// </summary>
    public static int CriticalRate(int gearCritRate, double dexBonus)
    {
        const int maxPCritRate = 500;
        double val = Math.Min(gearCritRate * dexBonus * 10, maxPCritRate);
        return (int)(val + 0.5);
    }

    /// <summary>
    /// Mobius <c>FuncAtkEvasion</c> base 0: <c>√DEX · 6 + level</c>, +<c>(level − 69) + 2</c> above 69, minus the optional shield
    /// evasion penalty. Unrounded (see <see cref="Accuracy"/>).
    /// </summary>
    public static double Evasion(int dex, int level, int shieldEvasionPenalty = 0)
    {
        int lv = Math.Max(1, level);
        double value = Math.Sqrt(Math.Max(0, dex)) * 6 + lv;
        if (lv > 69)
            value += lv - 69 + 2;
        return value - shieldEvasionPenalty;
    }

    public static double ShieldBlockRate(double shieldRate, double dexBonus, bool shielded) =>
        shielded ? shieldRate * dexBonus : 0;

    /// <summary>
    /// Mobius <c>FuncMAtkCritical</c> base before skill-stat folds (not yet ·10 ‰).
    /// Armed → WIT bonus; unarmed → 1.
    /// </summary>
    public static double MagicCriticalBase(bool armed, double witBonus) =>
        armed ? witBonus : 1d;
}

/// <summary>
/// Pre-mod player combat numbers: formula layer output that Zone folds with <c>CombatStatMods</c>.
/// </summary>
public readonly record struct PlayerFormulaBases(
    double PAtk,
    double MAtk,
    double PDef,
    double MDef,
    double PAtkSpd,
    double MAtkSpd,
    double Accuracy,
    int CritRate,
    double Evasion,
    double ShieldRate,
    double MagicCritBase)
{
    public static PlayerFormulaBases From(
        PlayerEffectiveAttributes attrs,
        PlayerGearBases gear,
        double templateMAtkSpd,
        int level)
    {
        double levelMod = PlayerCombatFormulas.LevelMod(level);
        int shieldPenalty = gear.Shielded ? gear.ShieldEvasionPenalty : 0;
        return new PlayerFormulaBases(
            PlayerCombatFormulas.PhysicalAttack(gear.PAtk, attrs.StrBonus, levelMod),
            PlayerCombatFormulas.MagicalAttack(gear.MAtk, attrs.IntBonus, levelMod),
            PlayerCombatFormulas.PhysicalDefence(gear.PDef, levelMod),
            PlayerCombatFormulas.MagicalDefence(gear.MDef, attrs.MenBonus, levelMod),
            PlayerCombatFormulas.PhysicalAttackSpeed(gear.PAtkSpd, attrs.DexBonus),
            PlayerCombatFormulas.MagicalAttackSpeed(templateMAtkSpd, attrs.WitBonus),
            PlayerCombatFormulas.Accuracy(attrs.Dex, level),
            PlayerCombatFormulas.CriticalRate(gear.CritRate, attrs.DexBonus),
            PlayerCombatFormulas.Evasion(attrs.Dex, level, shieldPenalty),
            PlayerCombatFormulas.ShieldBlockRate(gear.ShieldRate, attrs.DexBonus, gear.Shielded),
            PlayerCombatFormulas.MagicCriticalBase(gear.Armed, attrs.WitBonus));
    }
}

/// <summary>
/// Skill id → level map fed into <c>skill-passives.json</c>.
/// Higher level wins on id collision (enchanted learned / clan / gear).
/// </summary>
public static class PlayerPassiveSources
{
    public static Dictionary<int, int> Merge(
        IReadOnlyDictionary<int, int> knownSkills,
        IReadOnlyDictionary<int, int> clanSkills,
        IReadOnlyDictionary<int, int>? gearSkills = null,
        IReadOnlyDictionary<int, int>? cursedSkills = null)
    {
        int gearCount = gearSkills?.Count ?? 0;
        int curseCount = cursedSkills?.Count ?? 0;
        var map = new Dictionary<int, int>(knownSkills.Count + clanSkills.Count + gearCount + curseCount);
        MergeInto(map, knownSkills);
        MergeInto(map, clanSkills);
        if (gearSkills != null)
            MergeInto(map, gearSkills);
        if (cursedSkills != null)
            MergeInto(map, cursedSkills);
        return map;
    }

    /// <summary>
    /// Known, clan and gear skill maps merged with higher level wins, enumerated in ascending skill id order so passive
    /// folding and wire lists do not depend on dictionary insert order.
    /// </summary>
    public static IEnumerable<KeyValuePair<int, int>> EnumerateOrdered(
        IReadOnlyDictionary<int, int> knownSkills,
        IReadOnlyDictionary<int, int> clanSkills,
        IReadOnlyDictionary<int, int>? gearSkills = null,
        IReadOnlyDictionary<int, int>? cursedSkills = null)
    {
        foreach (var pair in Merge(knownSkills, clanSkills, gearSkills, cursedSkills).OrderBy(static p => p.Key))
            yield return pair;
    }

    public static void MergeInto(Dictionary<int, int> target, IReadOnlyDictionary<int, int> source)
    {
        foreach (var (id, level) in source)
        {
            if (!target.TryGetValue(id, out int have) || level > have)
                target[id] = level;
        }
    }
}
