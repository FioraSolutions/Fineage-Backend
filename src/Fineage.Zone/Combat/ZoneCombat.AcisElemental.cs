using Fineage.Game;
using Fineage.Zone.World;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    public static bool TryParseAcisElement(string? name, out byte element)
    {
        element = (name ?? "").Trim().ToUpperInvariant() switch
        {
            "FIRE" => 1,
            "WATER" => 2,
            "WIND" => 3,
            "EARTH" => 4,
            "HOLY" => 5,
            "DARK" => 6,
            _ => 0,
        };
        return element > 0;
    }

    static CombatStat AttackElementStat(byte element) =>
        element switch
        {
            1 => CombatStat.FirePower,
            2 => CombatStat.WaterPower,
            3 => CombatStat.WindPower,
            4 => CombatStat.EarthPower,
            5 => CombatStat.HolyPower,
            6 => CombatStat.DarkPower,
            _ => CombatStat.FirePower,
        };

    static double AttackElementValue(
        ZoneEntity? attacker, byte element,
        Func<ZoneEntity, CombatStatMods> statMods)
    {
        if (attacker == null)
            return 0d;
        return statMods(attacker).Apply(AttackElementStat(element), 0d);
    }

    static CombatStat DefenseElementStat(byte element) =>
        element switch
        {
            1 => CombatStat.FireRes,
            2 => CombatStat.WaterRes,
            3 => CombatStat.WindRes,
            4 => CombatStat.EarthRes,
            5 => CombatStat.HolyRes,
            6 => CombatStat.DarkRes,
            _ => CombatStat.FireRes,
        };

    /// <summary>aCis <c>getDefenseElementValue</c>: 1.0 with no resist; resist % lowers the value.</summary>
    static double DefenseElementValue(ZoneEntity target, byte element, Func<ZoneEntity, CombatStatMods> statMods)
    {
        double resistPercent = Math.Clamp(statMods(target).Apply(DefenseElementStat(element), 0d), 0d, 100d);
        return 1d - resistPercent / 100d;
    }

    /// <summary>aCis <c>Formulas.calcElemental(attacker, target, skill)</c> for skill resist checks.</summary>
    internal static double AcisElementalFactor(
        ZoneEntity? attacker, ZoneEntity target, byte element,
        Func<ZoneEntity, CombatStatMods> statMods,
        Func<ZoneEntity, PlayerCombatStats> playerStats)
    {
        _ = playerStats;
        double attack = AttackElementValue(attacker, element, statMods);
        double defense = DefenseElementValue(target, element, statMods);
        return 1 + (((attack / 10d) / 100d) - (1 - defense));
    }

    /// <summary>aCis <c>sqrt(calcElemental(...))</c> folded into <c>calcSkillVulnerability</c>.</summary>
    internal static double AcisElementalLandSqrtMultiplier(
        ZoneEntity? attacker, ZoneEntity target, string elementName,
        Func<ZoneEntity, CombatStatMods> statMods,
        Func<ZoneEntity, PlayerCombatStats> playerStats)
    {
        if (!TryParseAcisElement(elementName, out byte element))
            return 1d;
        return Math.Sqrt(Math.Max(0, AcisElementalFactor(attacker, target, element, statMods, playerStats)));
    }
}