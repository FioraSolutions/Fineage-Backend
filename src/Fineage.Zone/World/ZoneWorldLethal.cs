using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius <c>Lethal</c> effect (<c>dist/game/data/scripts/handlers/effecthandlers/Lethal.java</c>, <c>onStart</c>
/// <c>:52-108</c>) as one rule for every path that can roll it: a blow's Lethal row, the Lethal row of an ordinary
/// physical damage skill (Lethal Shot 343), and a skill whose only payload is Lethal.
///
/// There are exactly three ways into this file and they share both halves:
/// <list type="number">
/// <item><see cref="RollLethalFor"/> — the roll, the magic-level / lethalability gates and the caster's system
/// messages (<c>:60-70</c>, <c>:74-105</c>).</item>
/// <item><see cref="ApplyLethalOutcome"/> — the single write of a resolved outcome on the victim.</item>
/// </list>
/// A damage skill never folds Lethal into its damage number: the outcome rides beside the damage row
/// (<see cref="SkillHitRoll.Lethal"/>) and the region barrier applies it where the victim lives
/// (<c>ZoneWorldRegionBodies</c>), which is the same point Mobius writes it (after <c>notifyDamageReceived</c>).
///
/// The Java branches on the victim kind, never on the caster or on the skill:
/// <list type="bullet">
/// <item><c>target.isPlayer()</c> — full: CP and HP to 1 (<c>:76-82</c>); half: CP to 1, HP untouched
/// (<c>:95-100</c>).</item>
/// <item><c>target.isMonster() || target.isSummon()</c> — full: HP to 1 (<c>:84-88</c>); half: HP × 0.5
/// (<c>:102-106</c>).</item>
/// </list>
/// Fineage stores a summon as <see cref="ZoneEntityKind.Npc"/> carrying <see cref="ZoneEntity.Summon"/>, so that
/// victim-kind question is asked in exactly one place here, instead of being spelled out at every call site.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>SystemMessageId.YOUR_LETHAL_STRIKE_WAS_SUCCESSFUL</c> (1668).</summary>
    public const int SysMsgLethalSuccess = 1668;

    /// <summary>
    /// Mobius <c>Creature.isLethalable</c> (<c>Creature.java:6424</c>, class default true at <c>:247</c>): raid bosses
    /// and grand bosses (<c>RaidBoss.java:50</c> / <c>GrandBoss.java:46</c>) opt out by type, and an AI script that
    /// calls <c>setLethalable(false)</c> (<c>NonLethalableNpcs.java:47</c>) is transcribed into <c>npcs.json</c> as
    /// <c>lethalable: false</c> and read from the template here. Every player, monster and summon stays lethalable.
    /// </summary>
    internal static bool Lethalable(ZoneEntity target) =>
        target.Kind != ZoneEntityKind.Npc ||
        (target.NpcType is not ("RaidBoss" or "GrandBoss") && target.NpcLethalable);

    /// <summary>
    /// The caster's Lethal messages: <c>YOUR_LETHAL_STRIKE_WAS_SUCCESSFUL</c> on a full lethal and
    /// <c>HALF_KILL</c> on a half one (<c>Lethal.java:89</c>, <c>:105</c>). The one place those lines go out, so a
    /// new Lethal roll site cannot forget them.
    /// </summary>
    void AnnounceLethal(ZoneEntity caster, ZoneCombat.LethalOutcome lethal)
    {
        if (caster.Session == null)
            return;
        if (lethal == ZoneCombat.LethalOutcome.Full)
            ShotNotice(caster.Session, SysMsgLethalSuccess, "Your lethal strike was successful!");
        else if (lethal == ZoneCombat.LethalOutcome.Half)
            ShotNotice(caster.Session, 0, "Half-Kill!");
    }

    /// <summary>
    /// The Lethal roll of a skill whose damage formula does not own it: an ordinary physical strike (Lethal Shot 343)
    /// and a skill whose only payload is Lethal. Mobius <c>Lethal.onStart</c> gates on the skill's magic level
    /// (<c>:60</c>), on <c>isLethalable</c> / <c>isInvul</c> (<c>:65-68</c>) and then rolls
    /// <see cref="ZoneCombat.RollLethal"/>; this is that one entry point.
    /// </summary>
    /// <param name="hpAfterDamage">HP the victim has left after the damage row that precedes the effect.</param>
    internal ZoneCombat.LethalOutcome RollLethalFor(ZoneEntity caster, ZoneEntity target, int fullLethal,
        int halfLethal, int magicLevel, int hpAfterDamage)
    {
        if (fullLethal <= 0 && halfLethal <= 0)
            return ZoneCombat.LethalOutcome.None;
        // Mobius Lethal.onStart :65-68 — no roll on non-lethalable or invulnerable victims.
        if (!Lethalable(target) || target.Invulnerable)
            return ZoneCombat.LethalOutcome.None;
        int mLvl = magicLevel > 0 ? magicLevel : caster.Level;
        var casterMods = PvpAttackerMods(caster);
        bool raidRelated = target.Kind == ZoneEntityKind.Npc
            && (target.NpcType is "RaidBoss" or "GrandBoss" || target.RaidMinion);
        bool blocked = ZoneCombat.AcisLethalBlocked(raidRelated, target.NpcType == "Door", target.NpcId);
        var outcome = ZoneCombat.RollAcisLethalHit(Rng(_combatRandom, caster), halfLethal, fullLethal, mLvl,
            caster.Level, target.Level, casterMods, blocked);
        AnnounceLethal(caster, outcome);
        return outcome;
    }

    /// <summary>
    /// The one write of a resolved Lethal outcome. Callers only decide <em>whether</em> it rolled
    /// (<see cref="RollLethalFor"/>); they never choose what the victim loses. A victim that the hit already killed
    /// takes nothing: Mobius runs the effect list only while the target is alive, and a full Lethal on a corpse would
    /// otherwise put it back on 1 HP.
    /// </summary>
    internal void ApplyLethalOutcome(ZoneEntity target, ZoneCombat.LethalOutcome outcome)
    {
        if (outcome == ZoneCombat.LethalOutcome.None || target.Dead || target.CurHp <= 0 || !Lethalable(target))
            return;

        // Mobius Lethal.java asks exactly one question about the victim — is it a player (<c>:76</c>, <c>:95</c>) —
        // and writes three vitals off that answer: a player's CP always goes to 1, a player's HP only on a full strike
        // (<c>:76-82</c>), while every other creature (monster, summon, pet) has no CP bar and loses HP instead
        // (<c>:84-88</c>, <c>:102-106</c>). Fineage stores a summon as an NPC carrying <see cref="ZoneEntity.Summon"/>,
        // so "is a player" is the same single predicate as the Java's.
        bool hasCpBar = target.Kind == ZoneEntityKind.Player;
        int hp = outcome == ZoneCombat.LethalOutcome.Full
            ? 1
            : hasCpBar
                ? target.CurHp
                : Math.Max(1, (int)(target.CurHp * 0.5));
        if (hasCpBar)
            target.CurCp = 1; // vital-write: Lethal sets CP directly, it is not damage routed through the CP barrier
        target.CurHp = hp;    // hp-write: Lethal.java:76-106 sets HP (1 / unchanged / ×0.5); it is never dealt as damage

        FanoutVitalsOf(target);
    }
}
