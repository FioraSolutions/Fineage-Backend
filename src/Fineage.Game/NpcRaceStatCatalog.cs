using System.Text.RegularExpressions;

namespace Fineage.Game;

/// <summary>
/// aCis <c>pAtk-*</c> / <c>pDef-*</c> creature-type stats (Formulas.calcPhysDam NPC race branch).
/// Eight categories × attack/defense = 16 XML stat names; Interlude data uses 14 (no UNDEAD/CONSTRUCT).
/// </summary>
public enum NpcRaceDamageCategory
{
    Insects,
    Animals,
    Plants,
    Monsters,
    Dragons,
    Giants,
    MagicCreature,
}

public static partial class NpcRaceStatCatalog
{
    public static readonly string[] AllStatKeys =
    [
        "pAtk-insects", "pDef-insects",
        "pAtk-animals", "pDef-animals",
        "pAtk-plants", "pDef-plants",
        "pAtk-monsters", "pDef-monsters",
        "pAtk-dragons", "pDef-dragons",
        "pAtk-giants", "pDef-giants",
        "pAtk-magicCreature", "pDef-magicCreature",
    ];

    static readonly HashSet<string> AllStatKeySet = new(AllStatKeys, StringComparer.Ordinal);

    [GeneratedRegex(@"^p(Atk|Def)-(insects|animals|plants|monsters|dragons|giants|magicCreature)$", RegexOptions.CultureInvariant)]
    private static partial Regex StatKeyPattern();

    public static bool IsNpcRaceStatKey(string statKey) => AllStatKeySet.Contains(statKey);

    public static bool TryParseStatKey(string statKey, out bool attack, out NpcRaceDamageCategory category)
    {
        attack = false;
        category = default;
        var m = StatKeyPattern().Match(statKey);
        if (!m.Success)
            return false;
        attack = m.Groups[1].Value == "Atk";
        category = m.Groups[2].Value switch
        {
            "insects" => NpcRaceDamageCategory.Insects,
            "animals" => NpcRaceDamageCategory.Animals,
            "plants" => NpcRaceDamageCategory.Plants,
            "monsters" => NpcRaceDamageCategory.Monsters,
            "dragons" => NpcRaceDamageCategory.Dragons,
            "giants" => NpcRaceDamageCategory.Giants,
            "magicCreature" => NpcRaceDamageCategory.MagicCreature,
            _ => default
        };
        return true;
    }

    /// <summary>Maps <c>npcs.json</c> / aCis template race to the Formulas.java <c>switch</c> branch.</summary>
    public static bool TryCategoryFromNpcRace(string? npcRace, out NpcRaceDamageCategory category)
    {
        category = default;
        if (string.IsNullOrWhiteSpace(npcRace))
            return false;
        switch (npcRace.Trim().ToUpperInvariant())
        {
            case "BEAST":
                category = NpcRaceDamageCategory.Monsters;
                return true;
            case "ANIMAL":
                category = NpcRaceDamageCategory.Animals;
                return true;
            case "PLANT":
                category = NpcRaceDamageCategory.Plants;
                return true;
            case "DRAGON":
                category = NpcRaceDamageCategory.Dragons;
                return true;
            case "BUG":
                category = NpcRaceDamageCategory.Insects;
                return true;
            case "GIANT":
                category = NpcRaceDamageCategory.Giants;
                return true;
            case "FAIRY":
            case "MAGICCREATURE":
            case "ELEMENTAL":
                category = NpcRaceDamageCategory.MagicCreature;
                return true;
            default:
                return false;
        }
    }

    /// <summary>
    /// aCis <c>Formulas.calcPhysDam</c>: multiplier only when <paramref name="targetIsNpc"/>; uses attacker
    /// pAtk-* and defender pDef-* for the target's creature category.
    /// </summary>
    public static double PhysDamageMultiplier(
        bool targetIsNpc,
        string? targetNpcRace,
        NpcRaceStatMods attacker,
        NpcRaceStatMods? defender)
    {
        if (!targetIsNpc)
            return 1d;
        if (!TryCategoryFromNpcRace(targetNpcRace, out var cat))
            return 1d;
        // DefenseBonus folds from 100 only when race pDef funcs exist; with no mods the formula term is 0 (neutral).
        double pAtk = attacker.IsEmpty ? 0d : attacker.AttackBonus(cat);
        double pDef = defender is { IsEmpty: false } ? defender.DefenseBonus(cat) : 0d;
        return 1d + (pAtk - pDef) / 100d;
    }
}

/// <summary>Folded pAtk-* / pDef-* funcs. Attack stats fold from 0; defense from 100 (aCis race pDef base).</summary>
public sealed class NpcRaceStatMods
{
    readonly double[] _attack = new double[7];
    readonly double[] _attackMul = Enumerable.Repeat(1d, 7).ToArray();
    readonly double?[] _attackSet = new double?[7];

    readonly double[] _defense = new double[7];
    readonly double[] _defenseMul = Enumerable.Repeat(1d, 7).ToArray();
    readonly double?[] _defenseSet = new double?[7];

    public static readonly NpcRaceStatMods None = new();

    public bool IsEmpty { get; private set; } = true;

    static int I(NpcRaceDamageCategory cat) => (int)cat;

    public void Add(NpcRaceStatFunc func, int level)
    {
        if (ReferenceEquals(this, None))
            throw new InvalidOperationException("NpcRaceStatMods.None is immutable.");
        int i = I(func.Category);
        double v = func.ValueAt(level);
        if (func.Attack)
            ApplyAtk(i, func.Op, v);
        else
            ApplyDef(i, func.Op, v);
        IsEmpty = false;
    }

    void ApplyAtk(int i, char op, double v)
    {
        switch (op)
        {
            case 'm': _attackMul[i] *= v; break;
            case 'a': _attack[i] += v; break;
            case 's': _attack[i] -= v; break;
            case '=': _attackSet[i] = v; break;
        }
    }

    void ApplyDef(int i, char op, double v)
    {
        switch (op)
        {
            case 'm': _defenseMul[i] *= v; break;
            case 'a': _defense[i] += v; break;
            case 's': _defense[i] -= v; break;
            case '=': _defenseSet[i] = v; break;
        }
    }

    public double AttackBonus(NpcRaceDamageCategory cat)
    {
        int i = I(cat);
        if (_attackSet[i] is double set)
            return set + _attack[i];
        return _attack[i] * _attackMul[i];
    }

    public double DefenseBonus(NpcRaceDamageCategory cat)
    {
        int i = I(cat);
        const double baseVal = 100d;
        if (_defenseSet[i] is double set)
            return set + _defense[i];
        return baseVal * _defenseMul[i] + _defense[i];
    }
}

public sealed record NpcRaceStatFunc(
    bool Attack,
    NpcRaceDamageCategory Category,
    char Op,
    double[] Values,
    string[]? Using = null,
    bool Resting = false,
    int? HpBelowPercent = null,
    bool Moving = false,
    bool Standing = false,
    string[]? NotUsing = null,
    string[]? UsingSlot = null,
    bool Running = false,
    bool? Night = null,
    int Order = 0)
{
    public double ValueAt(int level) => Values.Length == 0 ? 0 : Values[Math.Clamp(level, 1, Values.Length) - 1];
}