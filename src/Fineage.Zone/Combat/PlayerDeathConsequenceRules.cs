using Fineage.Game;
using Fineage.Game.Skills;

namespace Fineage.Zone.Combat;

/// <summary>
/// Mobius CT0 player death consequences without Zone wiring:
/// <c>Player.calculateDeathExpPenalty</c> (<c>Player.java:5318-5363</c>),
/// <c>Player.calculateDeathPenaltyBuffLevel</c> (<c>:11690-11720</c>),
/// <c>Player.restoreExp</c>, <c>Formulas.calculateSkillResurrectRestorePercent</c>, and
/// <c>Player.checkPlayerSkills</c> on delevel (<c>:12602-12640</c>).
/// </summary>
public static class PlayerDeathConsequenceRules
{
    /// <summary>Mobius <c>CommonSkill.LUCKY</c> (194).</summary>
    public const int LuckySkillId = 194;

    /// <summary>Mobius <c>Player.isLucky()</c>: <c>getLevel() &lt;= 9 &amp;&amp; isAffectedBySkill(LUCKY)</c>.</summary>
    public static bool IsLucky(int level, bool hasLuckySkill) =>
        level <= 9 && hasLuckySkill;

    /// <summary>Mobius <c>ExperienceData.getExpForLevel</c>; levels outside the table clamp to its ends.</summary>
    public static long ExpToBeLevel(ExperienceTable table, int level)
    {
        if (level <= 1)
            return 0;
        int highest = Math.Min(table.MaxLevel, table.HighestRow);
        if (level > highest)
            level = highest;
        return table.ExpToBeLevel(level);
    }

    /// <summary>Highest level whose cumulative exp is still &lt;= <paramref name="exp"/> (Mobius <c>removeExp</c>).</summary>
    public static int LevelForExp(ExperienceTable table, long exp)
    {
        int highest = Math.Min(table.MaxLevel, table.HighestRow);
        int level = 1;
        for (int candidate = 2; candidate <= highest; candidate++)
        {
            if (exp < table.ExpToBeLevel(candidate))
                break;
            level = candidate;
        }
        return level;
    }

    /// <summary>Outcome of applying Mobius death exp loss to a bar snapshot (no side effects).</summary>
    public readonly record struct DeathExpLossResult(
        long ExpBeforeDeath,
        long NewExp,
        int NewLevel,
        bool Deleveled,
        int DelevelAmount,
        long Lost)
    {
        public static DeathExpLossResult NoChange(long exp, int level) =>
            new(exp, exp, level, Deleveled: false, DelevelAmount: 0, Lost: 0);
    }

    /// <summary>
    /// Mobius <c>calculateDeathExpPenalty</c> on the current level bar.
    /// <paramref name="expLostMultiplier"/> models clan-war share, karma rate, and raid stat reductions.
    /// </summary>
    public static DeathExpLossResult ComputeDeathExpLoss(
        long currentExp,
        int currentLevel,
        DeathRuleCatalog rules,
        ExperienceTable table,
        double expLostMultiplier = 1.0d)
    {
        double percent = rules.PercentForLevel(currentLevel);
        if (percent <= 0d)
            return DeathExpLossResult.NoChange(currentExp, currentLevel);

        long levelBarStart = ExpToBeLevel(table, currentLevel);
        long levelBarEnd = ExpToBeLevel(table, currentLevel + 1);
        if (levelBarEnd <= levelBarStart)
            return DeathExpLossResult.NoChange(currentExp, currentLevel);

        long lost = rules.ExpLost(currentLevel, levelBarEnd - levelBarStart);
        if (expLostMultiplier != 1.0d)
            lost = (long)Math.Round(lost * expLostMultiplier);
        if (lost <= 0)
            return DeathExpLossResult.NoChange(currentExp, currentLevel);

        long before = currentExp;
        long newExp = Math.Max(0, before - lost);
        long actualLost = before - newExp;
        int level = currentLevel;
        if (newExp < levelBarStart && currentLevel > 1)
            level = LevelForExp(table, newExp);
        bool deleveled = level < currentLevel;
        return new(before, newExp, level, deleveled, currentLevel - level, actualLost);
    }

    /// <summary>Mobius <c>Rnd.get(1, 100) &lt;= chance</c>: inclusive roll against <see cref="DeathRuleCatalog.DeathPenaltyChance"/>.</summary>
    public static bool DeathPenaltyRollSucceeds(int chancePercent, int rollInclusive1To100) =>
        chancePercent > 0 && rollInclusive1To100 >= 1 && rollInclusive1To100 <= chancePercent;

    /// <summary>Raises Death Penalty by one when the roll succeeds; otherwise returns <paramref name="currentLevel"/>.</summary>
    public static int DeathPenaltyLevelAfterRoll(int currentLevel, int chancePercent, int rollInclusive1To100)
    {
        if (currentLevel >= DeathPenalty.MaxLevel || chancePercent <= 0)
            return currentLevel;
        return DeathPenaltyRollSucceeds(chancePercent, rollInclusive1To100)
            ? Math.Min(currentLevel + 1, DeathPenalty.MaxLevel)
            : currentLevel;
    }

    /// <summary>
    /// Mobius <c>Player.restoreExp</c>: <c>(expBeforeDeath - exp) * restorePercent / 100</c>. Zero restore clears nothing.
    /// </summary>
    public static long ComputeResurrectionExpGain(long expBeforeDeath, long currentExp, double restorePercent)
    {
        if (expBeforeDeath <= 0 || restorePercent <= 0d)
            return 0;
        long lost = Math.Max(0, expBeforeDeath - currentExp);
        return lost <= 0 ? 0 : (long)Math.Round(lost * restorePercent / 100d);
    }

    /// <summary>
    /// Mobius <c>Formulas.calculateSkillResurrectRestorePercent</c>: WIT bonus lifts the skill power, capped at 90
    /// (except exact 0 / 100 passthrough).
    /// </summary>
    public static double SkillResurrectRestorePercent(double skillPower, double witBonus)
    {
        double baseRestore = skillPower;
        if (baseRestore is 0d or 100d)
            return baseRestore;

        double restore = baseRestore * witBonus;
        if ((restore - baseRestore) > 20.0)
            restore += 20.0;
        restore = Math.Max(restore, baseRestore);
        return Math.Min(restore, 90.0);
    }

    /// <summary>
    /// Mobius <c>Player.checkPlayerSkills</c> under <c>DecreaseSkillOnDelevel</c>: mutates <paramref name="learnedSkills"/>.
    /// </summary>
    public static void ApplyDelevelSkillAdjustments(
        IDictionary<int, int> learnedSkills,
        int playerLevel,
        IReadOnlyList<ClassSkillTree> classTrees,
        int levelWindow = 9)
    {
        if (learnedSkills.Count == 0 || classTrees.Count == 0)
            return;

        foreach (var (skillId, learnedLevel) in learnedSkills.ToList())
        {
            bool inTree = classTrees.Any(t => t.Skills.Any(e => e.SkillId == skillId && e.Level == learnedLevel));
            if (!inTree)
                continue;

            int levelDiff = skillId == Expertise.SkillId ? 0 : levelWindow;
            var row = classTrees
                .SelectMany(t => t.Skills)
                .FirstOrDefault(e => e.SkillId == skillId && e.Level == learnedLevel);
            if (row.SkillId == 0 || playerLevel >= row.GetLevel - levelDiff)
                continue;

            int next = -1;
            foreach (var e in classTrees.SelectMany(t => t.Skills))
            {
                if (e.SkillId != skillId || e.Level > learnedLevel || e.Level <= next)
                    continue;
                if (playerLevel >= e.GetLevel - levelDiff)
                    next = e.Level;
            }

            if (next <= 0)
                learnedSkills.Remove(skillId);
            else
                learnedSkills[skillId] = next;
        }
    }
}