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

    static double AttackElementValue(
        ZoneEntity? attacker, byte element,
        Func<ZoneEntity, CombatStatMods> statMods)
    {
        if (attacker == null)
            return 0d;
        var mods = statMods(attacker);
        return element switch
        {
            1 => mods.Apply(CombatStat.FirePower, 0d),
            5 => mods.Apply(CombatStat.HolyPower, 0d),
            _ => 0d,
        };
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

    /// <summary>aCis <c>Formulas.calcElemental(attacker, target, skill)</c> for skill resist checks.</summary>
    internal static double AcisElementalFactor(
        ZoneEntity? attacker, ZoneEntity target, byte element,
        Func<ZoneEntity, CombatStatMods> statMods,
        Func<ZoneEntity, PlayerCombatStats> playerStats)
    {
        double attack = AttackElementValue(attacker, element, statMods);
        double defense = target.Kind == ZoneEntityKind.Player
            ? Math.Clamp(statMods(target).Apply(DefenseElementStat(element), 0d), 0d, 100d) / 100d
            : 0d;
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