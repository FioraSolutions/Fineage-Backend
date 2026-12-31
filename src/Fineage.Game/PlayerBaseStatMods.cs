namespace Fineage.Game;

/// <summary>
/// aCis <c>calcStat(STAT_STR|…)</c> folds on integer base attributes before <see cref="StatBonusTable"/> lookup.
/// SET → MUL → ADD/SUB per slot (same stages as <see cref="CombatStatMods"/>, scoped to six base stats).
/// </summary>
public sealed class PlayerBaseStatMods
{
    readonly double?[] _set = new double?[6];
    readonly double[] _mul = Enumerable.Repeat(1d, 6).ToArray();
    readonly double[] _add = new double[6];
    readonly bool[] _touched = new bool[6];

    public static readonly PlayerBaseStatMods None = new();

    public bool IsEmpty => !_touched.Any(x => x);

    public void Add(BaseStatFunc func, int level)
    {
        int i = (int)func.Slot;
        double v = func.ValueAt(level);
        switch (func.Op)
        {
            case 'm':
                _mul[i] *= v;
                break;
            case 'a':
                _add[i] += v;
                break;
            case 's':
                _add[i] -= v;
                break;
            case '=':
                _set[i] = v;
                break;
            default:
                return;
        }

        _touched[i] = true;
    }

    /// <summary>Apply folds; truncate toward zero once at the end (aCis integer base stat).</summary>
    public int Apply(StatSlot slot, int init)
    {
        int i = (int)slot;
        if (!_touched[i])
            return init;
        double value = init;
        if (_set[i] is { } setVal)
            value = setVal;
        value *= _mul[i];
        value += _add[i];
        return (int)value;
    }
}

/// <summary>Passive/buff func on STR/DEX/CON/INT/WIT/MEN (Mobius/aCis <c>Stats.*</c> names in XML).</summary>
public sealed record BaseStatFunc(
    StatSlot Slot,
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
    int Order = 64)
{
    public double ValueAt(int level) => Values.Length == 0 ? 0 : Values[Math.Clamp(level, 1, Values.Length) - 1];
}