namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>aCis 382 <c>MELEE_ATTACK_RANGE</c> for <c>calcSkillReflect</c>.</summary>
    public const int AcisMeleeAttackRange = 40;

    [Flags]
    public enum AcisSkillReflect : byte
    {
        Failed = 0,
        Succeed = 1,
        Vengeance = 2,
    }

    public readonly record struct AcisSkillReflectRequest(
        bool IgnoreResists,
        bool CanBeReflected,
        bool IsMagic,
        int AcisCastRange,
        string AcisSkillType,
        double ReflectSkillPhysicPct,
        double ReflectSkillMagicPct,
        double VengeancePdamPct,
        double VengeanceMdamPct);

    static readonly HashSet<string> ExcludedSkillTypes = new(StringComparer.Ordinal)
    {
        "BUFF",
        "REFLECT",
        "HEAL_PERCENT",
        "MANAHEAL_PERCENT",
        "HOT",
        "CPHOT",
        "MPHOT",
        "UNDEAD_DEFENSE",
        "AGGDEBUFF",
        "CONT",
    };

    static readonly HashSet<string> VengeanceSkillTypes = new(StringComparer.Ordinal)
    {
        "PDAM",
        "BLOW",
        "MDAM",
        "DEATHLINK",
        "CHARGEDAM",
    };

    /// <summary>Pinned aCis 382 <c>Formulas.calcSkillReflect</c> (PR A #1536).</summary>
    public static AcisSkillReflect CalcSkillReflect(Random rng, in AcisSkillReflectRequest req)
    {
        if (req.IgnoreResists || !req.CanBeReflected)
            return AcisSkillReflect.Failed;

        if (!req.IsMagic && (req.AcisCastRange == -1 || req.AcisCastRange > AcisMeleeAttackRange))
            return AcisSkillReflect.Failed;

        string skillType = (req.AcisSkillType ?? "").Trim().ToUpperInvariant();
        if (ExcludedSkillTypes.Contains(skillType))
            return AcisSkillReflect.Failed;

        byte reflect = 0;
        if (VengeanceSkillTypes.Contains(skillType))
        {
            double vengeanceChance = req.IsMagic ? req.VengeanceMdamPct : req.VengeancePdamPct;
            if (vengeanceChance > rng.Next(100))
                reflect |= (byte)AcisSkillReflect.Vengeance;
        }

        double reflectChance = req.IsMagic ? req.ReflectSkillMagicPct : req.ReflectSkillPhysicPct;
        if (rng.Next(100) < reflectChance)
            reflect |= (byte)AcisSkillReflect.Succeed;

        return (AcisSkillReflect)reflect;
    }

    public static bool SkillReflectBlocksEffect(AcisSkillReflect reflect) => reflect != AcisSkillReflect.Failed;

    /// <summary>aCis <c>Pdam</c>/<c>Blow</c> vengeance counter: <c>700 * targetPAtk / casterPDef</c>.</summary>
    public static int AcisVengeanceCounterDamage(double defenderPAtk, double attackerPDef) =>
        (int)(700d * defenderPAtk / Math.Max(1d, attackerPDef));

    public static bool SkillReflectSucceedApplies(AcisSkillReflect reflect, string? acisSkillType, bool damageSkillPath)
    {
        if (damageSkillPath &&
            string.Equals((acisSkillType ?? "").Trim(), "BLOW", StringComparison.OrdinalIgnoreCase))
            return reflect == AcisSkillReflect.Succeed;
        if (damageSkillPath)
            return (reflect & AcisSkillReflect.Succeed) != 0;
        return reflect == AcisSkillReflect.Succeed;
    }

    public static bool SkillReflectHasVengeance(AcisSkillReflect reflect) =>
        (reflect & AcisSkillReflect.Vengeance) != 0;

    static readonly HashSet<string> DisablersSkillTypes = new(StringComparer.Ordinal)
    {
        "STUN", "ROOT", "SLEEP", "CONFUSION", "AGGDAMAGE", "AGGREDUCE", "AGGREDUCE_CHAR", "AGGREMOVE", "MUTE",
        "FAKE_DEATH", "NEGATE", "CANCEL_DEBUFF", "PARALYZE", "ERASE", "BETRAY",
    };

    static readonly HashSet<string> DisablersReflectSwapTypes = new(StringComparer.Ordinal)
    {
        "ROOT", "STUN", "SLEEP", "PARALYZE", "MUTE",
    };

    /// <summary>aCis <c>Continuous</c> types that run <c>calcSkillReflect</c> victim swap (not Formulas early-fail types).</summary>
    static readonly HashSet<string> ContinuousReflectSwapTypes = new(StringComparer.Ordinal)
    {
        "DEBUFF", "DOT", "MDOT", "POISON", "BLEED", "FEAR", "WEAKNESS", "FUSION",
    };

    public static bool AcisDisablersSkillType(string? acisSkillType) =>
        DisablersSkillTypes.Contains((acisSkillType ?? "").Trim().ToUpperInvariant());

    public static bool AcisDisablersReflectSwap(string? acisSkillType, bool confusionOnlyOnAttackableNpc)
    {
        string t = (acisSkillType ?? "").Trim().ToUpperInvariant();
        if (t == "CONFUSION")
            return confusionOnlyOnAttackableNpc;
        return DisablersReflectSwapTypes.Contains(t);
    }

    public static bool AcisContinuousReflectSwap(string? acisSkillType) =>
        ContinuousReflectSwapTypes.Contains((acisSkillType ?? "").Trim().ToUpperInvariant());
}