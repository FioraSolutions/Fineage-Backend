using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>aCis <c>Formulas.calcPhysDam</c> / <c>calcMagicDam</c> PvP damage channel (skill null vs skill non-null vs magic).</summary>
    public enum PvpDamageChannel
    {
        /// <summary>Normal melee swing (<c>skill == null</c> → <c>PVP_PHYSICAL_DMG</c>).</summary>
        PhysicalAuto,
        /// <summary>Physical skill or non-magic <c>calcMagicDam</c> row → <c>PVP_PHYS_SKILL_DMG</c>.</summary>
        PhysicalSkill,
        /// <summary>Magic <c>calcMagicDam</c> with <c>skill.isMagic()</c> → <c>PVP_MAGICAL_DMG</c>.</summary>
        MagicalSkill,
    }

    /// <summary>
    /// Mobius/aCis <c>isPvP = attacker instanceof Playable &amp;&amp; target instanceof Playable</c>
    /// (backstab uses <c>target.isPlayer()</c> instead — pass that via <paramref name="targetPlayable"/>).
    /// </summary>
    public static bool PlayableVsPlayable(bool attackerPlayable, bool targetPlayable) =>
        attackerPlayable && targetPlayable;

    /// <summary>
    /// Attacker-side PvP damage multiplier from folded combat mods.
    /// aCis <c>ref/acis-382-stable/Formulas.java:628-634</c> (physical) and <c>:704-710</c> (magic).
    /// </summary>
    public static double PvpAttackerDamageMultiplier(CombatStatMods attackerMods, PvpDamageChannel channel,
        bool playableVsPlayable)
    {
        if (!playableVsPlayable)
            return 1d;
        var stat = channel switch
        {
            PvpDamageChannel.PhysicalAuto => CombatStat.PvpPhysDmg,
            PvpDamageChannel.PhysicalSkill => CombatStat.PvpPhysSkillDmg,
            PvpDamageChannel.MagicalSkill => CombatStat.PvpMagicalDmg,
            _ => throw new ArgumentOutOfRangeException(nameof(channel)),
        };
        return Math.Max(0d, attackerMods.Apply(stat, 1d));
    }

    /// <summary>Apply the folded attacker PvP damage term once (after random / traits, before int truncation).</summary>
    public static double ApplyPvpAttackerDamage(double damage, double pvpAttackerMultiplier) =>
        damage * Math.Max(0d, pvpAttackerMultiplier);
}