using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    public enum ShieldResult { None, Block, Perfect }

    /// <summary>
    /// Mobius <c>Formulas.calcShldUse</c> facing cone: <c>degreeside = shieldDefAngle + 120</c>.
    /// Aegis Stance sets the angle to 360, so the cone is a full circle. Default is a 120° arc
    /// (60° either side of the defender's heading).
    /// </summary>
    public static bool ShieldArcCovers(
        int defenderX, int defenderY, int defenderHeading, int attackerX, int attackerY, int shieldDefAngleBonus)
    {
        int degreeside = shieldDefAngleBonus + 120;
        if (degreeside >= 360)
            return true;
        double dir = AngleFrom(defenderX, defenderY, attackerX, attackerY);
        double headingDeg = defenderHeading / 182.044444444;
        double diff = Math.Abs(dir - headingDeg);
        if (diff > 180)
            diff = 360 - diff;
        return diff <= degreeside / 2.0;
    }

    /// <summary>
    /// Mobius <c>Formulas.calcShldUse</c>: rate = rShld · DEX bonus (×1.3 vs bows);
    /// perfect block when Rnd(100) &gt; 100 − 5, else block when rate &gt; Rnd(100).
    /// Facing is applied by the caller via <see cref="ShieldArcCovers"/> (rate 0 when out of arc).
    /// </summary>
    public static ShieldResult RollShield(Random rnd, double shieldRate, bool attackerBow)
    {
        if (shieldRate <= 1e-6)
            return ShieldResult.None;
        if (attackerBow)
            shieldRate *= 1.3;
        if (100 - PerfectShieldBlockPercent < rnd.Next(100))
            return ShieldResult.Perfect;
        return shieldRate > rnd.Next(100) ? ShieldResult.Block : ShieldResult.None;
    }

    /// <summary>Mobius <c>Formulas.calcHitMiss</c>: (80 + 2·(acc − eva))·10 ‰, clamped 200..980.</summary>
    public static int HitChancePermille(double accuracy, double evasion) => HitChancePermille(accuracy, evasion, 1d);

    /// <summary>calcHitMiss with HitConditionBonusData multiplier (Java int *= double truncates), then clamp 200..980.</summary>
    public static int HitChancePermille(double accuracy, double evasion, double conditionBonus) =>
        Math.Clamp((int)((int)((80 + 2 * (accuracy - evasion)) * 10) * conditionBonus), 200, 980);

    /// <summary>Mobius <c>Util.calculateHeadingFrom</c>: atan2 angle (0..360) · 182.044444444.</summary>
    public static int HeadingFrom(int fromX, int fromY, int toX, int toY)
    {
        double angle = AngleFrom(fromX, fromY, toX, toY);
        return (int)(angle * 182.044444444);
    }

    /// <summary>
    /// Inverse of <see cref="HeadingFrom"/>: a point <paramref name="distance"/> units along
    /// <paramref name="heading"/> (0 = +X / east, heading units are degrees · 182.044444444).
    /// </summary>
    public static (int X, int Y) PointAlongHeading(int x, int y, int heading, int distance)
    {
        double rad = (heading / 182.044444444) * Math.PI / 180.0;
        return (x + (int)Math.Round(Math.Cos(rad) * distance),
            y + (int)Math.Round(Math.Sin(rad) * distance));
    }

    /// <summary>Mobius <c>Util.calculateAngleFrom</c>: degrees 0..360 from (x1,y1) towards (x2,y2).</summary>
    public static double AngleFrom(int x1, int y1, int x2, int y2)
    {
        double angle = Math.Atan2(y2 - y1, x2 - x1) * 180 / Math.PI;
        return angle < 0 ? angle + 360 : angle;
    }

    const double HeadingToDegrees = 182.044444444;

    static double WrapAngleDiff(double angleDiff, double maxAngleDiff)
    {
        if (angleDiff <= -360 + maxAngleDiff)
            angleDiff += 360;
        if (angleDiff >= 360 - maxAngleDiff)
            angleDiff -= 360;
        return angleDiff;
    }

    static bool WithinAngle(double angleChar, int heading, double maxDiff = 60)
    {
        double diff = WrapAngleDiff(angleChar - heading / HeadingToDegrees, maxDiff);
        return Math.Abs(diff) <= maxDiff;
    }

    /// <summary>
    /// aCis <c>L2Character.isFacing</c> / Mobius <c>Creature.isFacing</c>: bearing from
    /// (<paramref name="fromX"/>,<paramref name="fromY"/>) to the target lies within
    /// <paramref name="attackArcDegrees"/> of <paramref name="heading"/> (half-arc each side).
    /// </summary>
    /// <remarks>
    /// Zero XY distance: stock aCis uses <c>atan2(0,0)=0°</c>, which rejects melee-stack victims when heading
    /// is not east. Fineage returns <c>true</c> here so co-located splash candidates are not dropped (#1539).
    /// </remarks>
    public static bool IsFacing(int fromX, int fromY, int toX, int toY, int heading, int attackArcDegrees)
    {
        if (fromX == toX && fromY == toY)
            return true;
        double maxAngleDiff = attackArcDegrees / 2.0;
        double angleTarget = AngleFrom(fromX, fromY, toX, toY);
        double angleChar = heading / HeadingToDegrees;
        double angleDiff = WrapAngleDiff(angleChar - angleTarget, maxAngleDiff);
        return Math.Abs(angleDiff) <= maxAngleDiff;
    }

    /// <summary>Exposes the signed degree gap used by <see cref="IsFacing"/> (for combat trace / tests).</summary>
    public static double FacingAngleDiffDegrees(int fromX, int fromY, int toX, int toY, int heading)
    {
        if (fromX == toX && fromY == toY)
            return 0;
        double angleTarget = AngleFrom(fromX, fromY, toX, toY);
        double angleChar = heading / HeadingToDegrees;
        return WrapAngleDiff(angleChar - angleTarget, 180);
    }

    /// <summary>Mobius <c>Creature.isBehind</c>: angle attacker→target within 60° of the target's heading.</summary>
    public static bool IsBehind(int ax, int ay, int tx, int ty, int targetHeading) =>
        WithinAngle(AngleFrom(ax, ay, tx, ty), targetHeading);

    /// <summary>Mobius <c>Creature.isInFrontOf</c>: angle target→attacker within 60° of the target's heading.</summary>
    public static bool IsInFrontOf(int ax, int ay, int tx, int ty, int targetHeading) =>
        WithinAngle(AngleFrom(tx, ty, ax, ay), targetHeading);

    /// <summary>
    /// Mobius position test used by positional stat funcs: <see cref="SkillPosition.Behind"/> /
    /// <see cref="SkillPosition.Front"/> / <see cref="SkillPosition.Side"/> (neither) from the attacker towards the target.
    /// </summary>
    public static SkillPosition PositionOf(int ax, int ay, int tx, int ty, int targetHeading)
    {
        if (IsBehind(ax, ay, tx, ty, targetHeading))
            return SkillPosition.Behind;
        if (IsInFrontOf(ax, ay, tx, ty, targetHeading))
            return SkillPosition.Front;
        return SkillPosition.Side;
    }

    /// <summary>
    /// Mobius <c>calcBlowDamage</c> / <c>calcBackstabDamage</c> halve the positional crit-damage bonus:
    /// <c>criticalModPos = ((critDmgPos − 1) / 2) + 1</c>. A plain attack (<c>calcPhysDam</c>) uses it as-is.
    /// </summary>
    public static double BlowPositionalCritDamage(double critDmgPos) => (critDmgPos - 1) / 2 + 1;

    /// <summary>
    /// Mobius <c>Formulas.calcCrit</c> for a plain attack: <c>calcStat(CRITICAL_RATE_POS, getCriticalHit(target))</c>,
    /// truncated by the caller and capped at <see cref="MaxCritPermille"/> at roll time.
    /// </summary>
    public static int PositionalCritPermille(int critPermille, double critRatePos) =>
        (int)(critPermille * Math.Max(0, critRatePos));

    /// <summary>
    /// Mobius <c>HitConditionBonusData.getConditionBonus</c>: 100 + high/low (Δz &gt; ±50) + dark (night) + back/front/side, /100, min 0.
    /// Rain is unsupported in Mobius as well.
    /// </summary>
    public static double HitConditionBonus(int ax, int ay, int az, int tx, int ty, int tz, int targetHeading, bool night = false)
    {
        double mod = 100;
        if (az - tz > 50) mod += HitBonusHigh;
        else if (az - tz < -50) mod += HitBonusLow;
        if (night) mod += HitBonusDark;
        if (IsBehind(ax, ay, tx, ty, targetHeading)) mod += HitBonusBack;
        else if (IsInFrontOf(ax, ay, tx, ty, targetHeading)) mod += HitBonusFront;
        else mod += HitBonusSide;
        return Math.Max(mod / 100, 0);
    }

    /// <summary>Mobius FuncAtkAccuracy / FuncAtkEvasion: base + sqrt(DEX)·6 + level.</summary>
    public static double AccuracyOrEvasion(double baseValue, int dex, int level) =>
        baseValue + Math.Sqrt(Math.Max(0, dex)) * 6 + Math.Max(1, level);

    /// <summary>Mobius <c>PlayerConfig.MAX_EVASION</c> default.</summary>
    public const int MaxEvasion = 250;

    /// <summary>
    /// Mobius <c>FuncAtkAccuracy</c> on a non-player: <c>√DEX · 6 + level</c>, +<c>level − 76</c> above 77, +<c>level − 69</c>
    /// above 69. The XML <c>attack accuracy</c> is a "TODO: implement me" in <c>NpcData</c> and never read.
    /// </summary>
    public static double NpcAccuracyBase(int dex, int level)
    {
        double value = Math.Sqrt(Math.Max(0, dex)) * 6 + level;
        if (level > 77)
            value += level - 76;
        if (level > 69)
            value += level - 69;
        return value;
    }

    /// <summary>Mobius <c>FuncAtkEvasion</c> on a non-player: <c>√DEX · 6 + level</c>, +<c>(level − 69) + 2</c> above 69.</summary>
    public static double NpcEvasionBase(int dex, int level)
    {
        double value = Math.Sqrt(Math.Max(0, dex)) * 6 + level;
        if (level > 69)
            value += level - 69 + 2;
        return value;
    }

    /// <summary><c>CreatureStat.getAccuracy</c>: <c>(int)Math.round(calcStat)</c>.</summary>
    public static int RoundedAccuracy(double accuracy) => (int)Math.Floor(accuracy + 0.5);

    /// <summary><c>CreatureStat.getEvasionRate</c>: <c>min((int)Math.round(calcStat), MAX_EVASION)</c>.</summary>
    public static int RoundedEvasion(double evasion) => Math.Min((int)Math.Floor(evasion + 0.5), MaxEvasion);

    /// <summary>
    /// One melee swing (Mobius doAttack → calcHitMiss, calcCrit, calcPhysDam): miss → (0, Miss);
    /// crit doubles; damage × (1 + Rnd[−random, random] / 100).
    /// </summary>
    public static (int Damage, byte Flags) RollMelee(Random rnd, double pAtk, double pDef, double accuracy, double evasion,
        int critPermille, int randomPercent) =>
        RollMelee(rnd, pAtk, pDef, accuracy, evasion, critPermille, randomPercent, false, 0, 0, 0, false);

    public static (int Damage, byte Flags) RollMelee(Random rnd, double pAtk, double pDef, double accuracy, double evasion,
        int critPermille, int randomPercent, bool soulshot, int shotGrade, double shieldRate, int shieldDef, bool attackerBow) =>
        RollMelee(rnd, pAtk, pDef, accuracy, evasion, critPermille, randomPercent, soulshot, shotGrade, shieldRate, shieldDef, attackerBow, 1d);

    public static (int Damage, byte Flags) RollMelee(Random rnd, double pAtk, double pDef, double accuracy, double evasion,
        int critPermille, int randomPercent, bool soulshot, int shotGrade, double shieldRate, int shieldDef, bool attackerBow,
        double hitConditionBonus) =>
        RollMelee(rnd, pAtk, pDef, accuracy, evasion, critPermille, randomPercent, soulshot, shotGrade, shieldRate, shieldDef,
            attackerBow, hitConditionBonus, 1d);

    public static (int Damage, byte Flags) RollMelee(Random rnd, double pAtk, double pDef, double accuracy, double evasion,
        int critPermille, int randomPercent, bool soulshot, int shotGrade, double shieldRate, int shieldDef, bool attackerBow,
        double hitConditionBonus, double critDamageMod) =>
        RollMelee(rnd, pAtk, pDef, accuracy, evasion, critPermille, randomPercent, soulshot, shotGrade, shieldRate, shieldDef,
            attackerBow, hitConditionBonus, critDamageMod, 1d);

    /// <summary>
    /// Full swing: miss → shield → crit → calcPhysDam. Soulshot doubles P.Atk (flag 0x10 | grade); shield block
    /// adds sDef to P.Def, perfect block deals 1 (flag 0x40). Crit damage · <paramref name="critDamageMod"/>
    /// (<c>Stat.CRITICAL_DAMAGE</c>, default 1). <paramref name="weaponTraitBonus"/> is Mobius
    /// <c>calcWeaponTraitBonus</c> (default 1). <paramref name="critDamageAdd"/> is Mobius
    /// <c>Stat.CRITICAL_DAMAGE_ADD</c> (Vicious Stance, Critical Power, crit-damage SA): a flat term added on crit.
    /// </summary>
    public static (int Damage, byte Flags) RollMelee(Random rnd, double pAtk, double pDef, double accuracy, double evasion,
        int critPermille, int randomPercent, bool soulshot, int shotGrade, double shieldRate, int shieldDef, bool attackerBow,
        double hitConditionBonus, double critDamageMod, double weaponTraitBonus, double critDamageAdd = 0,
        double proximity = 1d, double pvpAttackerMultiplier = 1d, CombatStatMods? targetDefenceMods = null,
        CombatStat? weaponVulnStat = null)
    {
        byte ssFlags = soulshot ? (byte)(HitFlagSoulshot | (shotGrade & 0x0F)) : (byte)0;
        if (rnd.Next(1000) >= HitChancePermille(accuracy, evasion, hitConditionBonus))
            return (0, (byte)(HitFlagMiss | ssFlags));
        var shield = RollShield(rnd, shieldRate, attackerBow);
        byte flags = (byte)(ssFlags | (shield != ShieldResult.None ? HitFlagShield : 0));
        if (shield == ShieldResult.Perfect)
            return (1, flags);
        bool crit = Math.Clamp(critPermille, 0, MaxCritPermille) > rnd.Next(1000);
        if (soulshot)
            pAtk *= 2;
        if (shield == ShieldResult.Block)
            pDef += shieldDef;
        double damage = PhysDamCoefficient * Math.Max(0d, pAtk) * Math.Max(0d, proximity) / Math.Max(1d, pDef);
        if (crit)
        {
            damage *= 2 * Math.Max(0, critDamageMod);
            // Mobius calcPhysDam crit branch: + CRITICAL_DAMAGE_ADD · 77 / defence (flat, not scaled).
            if (critDamageAdd > 0)
                damage += critDamageAdd * 77d / Math.Max(1d, pDef);
        }
        if (randomPercent > 0)
            damage *= 1 + rnd.Next(-randomPercent, randomPercent + 1) / 100d;
        damage *= Math.Max(0, weaponTraitBonus);
        damage = ApplyWeaponVulnerability(damage, weaponVulnStat, targetDefenceMods ?? CombatStatMods.None);
        damage = ApplyPvpAttackerDamage(damage, pvpAttackerMultiplier);
        if (damage <= 0)
            return (0, (byte)(flags | (crit ? HitFlagCrit : 0)));
        return (Math.Max(1, (int)damage), (byte)(flags | (crit ? HitFlagCrit : 0)));
    }

    /// <summary>
    /// Mobius <c>Formulas.calcWeaponTraitBonus</c>: <c>1 − (defenceTraits[weapon] − 1)</c>.
    /// <paramref name="defenceTraits"/> keys are Fineage tokens (<c>sword</c>, <c>bow</c>, …) from
    /// <c>npcs.json</c> / <see cref="Npcs.NpcTemplate.DefenceTraits"/>. Missing → 1.
    /// Fist weapons prefer <c>dualfist</c> (Mobius DualFist gloves) then <c>fist</c>.
    /// </summary>
}
