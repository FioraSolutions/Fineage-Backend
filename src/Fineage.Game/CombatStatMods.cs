namespace Fineage.Game;

/// <summary>Combat stats a buff/debuff function can touch (Mobius Stat names in parentheses).</summary>
public enum CombatStat
{
    PAtk,          // pAtk
    PDef,          // pDef
    MAtk,          // mAtk
    MDef,          // mDef
    PAtkSpd,       // pAtkSpd
    MAtkSpd,       // mAtkSpd
    Accuracy,      // accCombat
    Evasion,       // rEvas
    CritRate,      // critRate
    RunSpd,        // runSpd = Stat.MOVE_SPEED
    RegHp,         // regHp
    RegMp,         // regMp
    WeightLimit,   // weightLimit
    WeightPenalty, // weightPenalty
    MCritRate,     // mCritRate
    MagicCritDmg,  // mCritPower
    CritDmg,       // critDmg
    CritDmgAdd,    // critDmgAdd (flat, Vicious Stance / Critical Power / SA)
    CritVuln,      // critVuln (aCis Stats.CRIT_VULN on incoming crit-style damage)
    CritRatePos,   // critRatePos (Focus Chance 356: multiplier on the plain-attack crit rate, by attack side)
    CritDmgPos,    // critDmgPos (Focus Power 357 / Focus Death 355: multiplier on crit damage, by attack side)
    BlowRate,      // blowRate
    LethalRate,    // lethalRate (aCis Formulas.calcLethal)
    PSkillEvasion, // pSkillEvas
    PvpPhysDmg,    // pvpPhysDmg (Mobius PVP_PHYSICAL_DMG)
    PvpPhysSkillDmg, // pvpPhysSkillsDmg (Mobius PVP_PHYS_SKILL_DMG)
    PvpMagicalDmg, // pvpMagicalDmg (aCis PVP_MAGICAL_DMG)
    PvpPhysSkillDef, // pvpPhysSkillsDef (Mobius PVP_PHYS_SKILL_DEF)
    DefCritDamage,   // defCritDamage (Heavy Armor Mastery: multiplier on incoming critical damage)
    DefCritRate,     // defCritRate (Light Armor Mastery / Eye of Pa'agrio: incoming crit rate multiplier)
    DefCritRateAdd,  // defCritRateAdd (flat reduction of the incoming crit rate)
    DefCritDamageAdd, // defCritDamageAdd (flat, value not a multiplier: adds that much critical damage)
    MaxHp,         // maxHp
    MaxMp,         // maxMp
    MaxCp,         // maxCp
    HealEffect,    // healEffect
    PReuse,        // pReuse
    MReuse,        // mReuse
    DReuse,        // dReuse
    SDef,          // sDef
    RShld,         // rShld
    ReflectDam,    // reflectDam
    ReflectSkillPhysic, // reflectSkillPhysic
    ReflectSkillMagic,  // reflectSkillMagic
    VengeancePdam, // vengeancePdam
    VengeanceMdam, // vengeanceMdam
    AbsorbDam,     // absorbDam
    PhysicalMpConsumeRate, // physicalMpConsumeRate
    MagicalMpConsumeRate,  // magicalMpConsumeRate
    DanceMpConsumeRate,    // danceMpConsumeRate
    ShieldDefAngle,        // shieldDefAngle
    SkillCritical,         // skillCritical (Mobius legacy; Interlude mastery uses SkillMastery)
    SkillCriticalProbability, // skillCriticalProbability (Mobius legacy)
    SkillMastery,          // skillMastery (aCis Stats.SKILL_MASTERY)
    AtkCountMax,   // atkCountMax
    PowerAttackAngle, // powerAttackAngle (Mobius/aCis Stats.POWER_ATTACK_ANGLE; pole frontal arc)
    PAtkRange,     // pAtkRange
    Breath,        // breath
    Fall,          // fall
    CancelVuln,    // cancelVuln
    DebuffVuln,    // debuffVuln
    BleedVuln,     // bleedVuln
    PoisonVuln,    // poisonVuln
    StunVuln,      // stunVuln
    ParalyzeVuln,  // paralyzeVuln
    RootVuln,      // rootVuln
    SleepVuln,     // sleepVuln
    DerangementVuln, // derangementVuln (mute/fear/confusion/…)
    HolyPower,     // holyPower
    FirePower,     // firePower (Infernal Form)
    WaterPower,    // waterPower
    WindPower,     // windPower
    EarthPower,    // earthPower
    DarkPower,     // darkPower
    DarkRes,       // darkRes
    HolyRes,       // holyRes
    FireRes,       // fireRes
    WaterRes,      // waterRes
    WindRes,       // windRes
    EarthRes,      // earthRes
    TransDam,      // transDam (Transfer Pain: percent of incoming damage sent to the servitor)
    ManaShield,    // manaShield (Arcane Shield 1556: MANA_SHIELD_PERCENT)
    TransDamToPlayer, // transDamToPlayer (TRANSFER_DAMAGE_TO_PLAYER)
    Cancel,        // cancel / ATTACK_CANCEL (Concentration: folded onto calcAtkBreak init)
    DamageZoneVuln, // damageZoneVuln (Dance of Protection)
    RegCp,         // regCp (Mobius REGENERATE_CP_RATE: Clan Morale, Apella sets, Grade Penalty)
    // aCis Stats.*_WPN_VULN (Formulas.calcPhysDam / calcBlowDamage: target.calcStat(stat, damage, …)).
    BowWpnVuln,
    BluntWpnVuln,
    DaggerWpnVuln,
    SwordWpnVuln,
    DualWpnVuln,
    DualFistWpnVuln,
    PoleWpnVuln,
    BigSwordWpnVuln,
    BigBluntWpnVuln,
}

/// <summary>
/// Attacker's side relative to the target for Mobius positional funcs
/// (<c>&lt;player front="true"/&gt;</c>, <c>&lt;player behind="true"/&gt;</c>, and the <c>and</c> of both negated = side).
/// </summary>
public enum SkillPosition
{
    /// <summary>No target yet / no positional condition — positional funcs are skipped.</summary>
    None = 0,
    Front,
    Side,
    Behind
}

/// <param name="Using">Mobius <c>&lt;using kind&gt;</c> condition (upper-case kinds); null = unconditional.</param>
/// <param name="Resting">
/// Mobius <c>&lt;player resting="true"/&gt;</c> condition (Vital Force 148 HP/MP regen): applies only while seated.
/// </param>
/// <param name="Position">
/// Mobius <c>&lt;player front|behind&gt;</c> condition (Focus Chance 356 crit rate, Focus Power 357 crit damage):
/// the func applies only when the owner attacks from that side; <see cref="SkillPosition.None"/> = unconditional.
/// </param>
/// <param name="HpBelowPercent">
/// Mobius <c>&lt;player hp="30"/&gt;</c> (Final Frenzy / Final Fortress): the func applies only when current HP
/// is at or below this percent. Null = unconditional.
/// </param>
/// <param name="Running">
/// aCis <c>ConditionPlayerState.RUNNING</c> (Esprit 171): moving and run gait, not walk-only or standing.
/// </param>
/// <param name="Night">
/// aCis <c>ConditionGameTime</c> (Shadow Sense 294): applies only at in-game night when true, or day when false.
/// </param>
/// <param name="Order">aCis XML <c>order</c> hex (0x10…0x40); preserved for ordered folds (#1620 AtkCountMax).</param>
public sealed record SkillStatFunc(
    CombatStat Stat,
    char Op,
    double[] Values,
    string[]? Using = null,
    bool Resting = false,
    SkillPosition Position = SkillPosition.None,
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

public sealed record SkillStatEffect(int SkillId, string Name, int Levels, IReadOnlyList<SkillStatFunc> Funcs)
{
    /// <summary>
    /// Mobius skill-level <c>&lt;cond&gt;&lt;using kind&gt;</c> (Focus Chance 356 / Focus Power 357 need a dagger).
    /// Mobius refuses the cast with SysMsg 113 when the owner does not wear one; null = no gate.
    /// </summary>
    public string[]? Using { get; init; }

    /// <summary>aCis <c>Stats.STR</c> / … folds (armor set 35xx) before bonus-table lookup.</summary>
    public IReadOnlyList<BaseStatFunc> BaseStatFuncs { get; init; } = [];

    /// <summary>aCis <c>pAtk-*</c> / <c>pDef-*</c> funcs (#1624 A2).</summary>
    public IReadOnlyList<NpcRaceStatFunc> NpcRaceFuncs { get; init; } = [];
}

/// <summary>
/// Accumulated stat functions from active abnormals / passives. Stats in <see cref="SkillStatOrderCatalog"/> fold in aCis
/// <c>order</c> inside <see cref="Apply"/>; all other stats use SET → MUL → ADD buckets.
/// </summary>
public sealed class CombatStatMods
{
    readonly record struct OrderedEntry(int Order, int Tie, char Op, double Value);

    readonly double[] _mul = Enumerable.Repeat(1d, Enum.GetValues<CombatStat>().Length).ToArray();
    readonly double[] _add = new double[Enum.GetValues<CombatStat>().Length];
    readonly double?[] _set = new double?[Enum.GetValues<CombatStat>().Length];
    readonly double[] _baseMul = new double[Enum.GetValues<CombatStat>().Length];
    readonly double[] _elemSubDivDenom = Enumerable.Repeat(1d, Enum.GetValues<CombatStat>().Length).ToArray();
    readonly bool[] _elemSubDivUsed = new bool[Enum.GetValues<CombatStat>().Length];

    List<OrderedEntry>?[]? _ordered;
    bool[]? _orderedSorted;
    int _tie;

    public static readonly CombatStatMods None = new();

    public bool IsEmpty { get; private set; } = true;

    static bool IsElementalResist(CombatStat stat) =>
        stat is CombatStat.FireRes or CombatStat.WaterRes or CombatStat.WindRes or CombatStat.EarthRes
            or CombatStat.HolyRes or CombatStat.DarkRes;

    public void Add(SkillStatFunc func, int level)
    {
        if (ReferenceEquals(this, None))
            throw new InvalidOperationException("CombatStatMods.None is immutable; allocate a new CombatStatMods before Add.");
        int order = func.Order;
        if (order == 0)
            order = SkillStatOrderCatalog.DefaultOrderForOp(func.Op);
        int i = (int)func.Stat;
        double v = func.ValueAt(level);
        if (IsElementalResist(func.Stat) && func.Op == 'v')
        {
            _elemSubDivUsed[i] = true;
            _elemSubDivDenom[i] *= 1d - v / 100d;
            IsEmpty = false;
            return;
        }

        if (SkillStatOrderCatalog.NeedsOrderedFold(func.Stat))
        {
            _ordered ??= new List<OrderedEntry>?[Enum.GetValues<CombatStat>().Length];
            _orderedSorted ??= new bool[Enum.GetValues<CombatStat>().Length];
            _ordered[i] ??= new List<OrderedEntry>();
            _ordered[i]!.Add(new OrderedEntry(order, _tie++, func.Op, v));
            _orderedSorted[i] = false;
            IsEmpty = false;
            return;
        }

        switch (func.Op)
        {
            case 'm': _mul[i] *= v; break;
            case 'a': _add[i] += v; break;
            case 's': _add[i] -= v; break;
            case '=': _set[i] = v; break;
            case 'b': _baseMul[i] += v; break;
            case 'p': _mul[i] *= 1d - v / 100d; break;
            case 'v': return;
            default: return;
        }
        IsEmpty = false;
    }

    /// <summary>
    /// aCis <c>Creature.getDefenseElementValue</c> / <c>calcStat(Stats.*_RES, 1, …)</c> after folding effect funcs.
    /// When no aCis-style funcs touched the resist, maps legacy Mobius percent adds via <c>1 − resist%/100</c>.
    /// </summary>
    public double AcisElementalDefenseValue(CombatStat resistStat)
    {
        int i = (int)resistStat;
        double defense = 1d - Apply(resistStat, 0d) / 100d;
        if (_elemSubDivUsed[i])
            defense /= _elemSubDivDenom[i];
        return defense;
    }

    /// <summary>
    /// Folds one stat: ordered stats run funcs sorted by <c>order</c>; others use Mobius SET → MUL → ADD buckets.
    /// </summary>
    public double Apply(CombatStat stat, double value)
    {
        int i = (int)stat;
        if (_ordered?[i] is { Count: > 0 } list)
        {
            EnsureOrderedSorted(i);
            return ApplyOrdered(list, value);
        }

        double baseMulTerm = _baseMul[i] != 0d ? value * _baseMul[i] : 0d;
        return (_set[i] ?? value) * _mul[i] + _add[i] + baseMulTerm;
    }

    void EnsureOrderedSorted(int statIndex)
    {
        if (_orderedSorted == null || _orderedSorted[statIndex])
            return;
        var list = _ordered![statIndex]!;
        list.Sort(static (a, b) =>
        {
            int c = a.Order.CompareTo(b.Order);
            return c != 0 ? c : a.Tie.CompareTo(b.Tie);
        });
        _orderedSorted[statIndex] = true;
    }

    static double ApplyOrdered(List<OrderedEntry> entries, double init)
    {
        double val = init;
        foreach (var e in entries)
        {
            val = e.Op switch
            {
                '=' => e.Value,
                'a' => val + e.Value,
                's' => val - e.Value,
                'm' => val * e.Value,
                'b' => val + init * e.Value,
                'p' => val * (1d - e.Value / 100d),
                'v' => val,
                _ => val
            };
        }
        return val;
    }

    public int Apply(CombatStat stat, int value) => (int)Apply(stat, (double)value);
}