namespace Fineage.Game.Skills;

/// <summary>
/// aCis 382 <c>L2SkillDrain</c> (ref/acis-382-stable/L2SkillDrain.java): drain base and HP restore from
/// <c>absorbPart</c> / <c>absorbAbs</c> on <c>skillType=DRAIN</c> skills.
/// </summary>
public static class AcisSkillDrain
{
    /// <summary>
    /// Port of <c>L2SkillDrain.useSkill</c> drain base (lines 59–77): playable attackers subtract target CP from
    /// rolled magic damage; others cap by target current HP when damage exceeds it.
    /// </summary>
      public static int DrainBase(int rolledDamage, bool targetIsPlayable, int targetCurCp, int targetCurHp)
    {
        if (rolledDamage <= 0)
            return 0;
        // L2SkillDrain.java:65 — CP is ignored for non-playable targets (monsters).
        if (targetIsPlayable && targetCurCp > 0)
            return rolledDamage < targetCurCp ? 0 : rolledDamage - targetCurCp;
        if (rolledDamage > targetCurHp)
            return Math.Max(0, targetCurHp);
        return rolledDamage;
    }

    /// <summary><c>hpAdd = absorbAbs + absorbPart * drainBase</c> (L2SkillDrain.java:79).</summary>
    public static double HpAdd(int drainBase, double absorbPart, int absorbAbs) =>
        absorbAbs + absorbPart * drainBase;
}