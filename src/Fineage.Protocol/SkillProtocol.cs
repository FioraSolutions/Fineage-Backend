namespace Fineage.Protocol;

/// <summary>
/// Zone skill wire. Request **50** (after siege 46–49). Replies **1065–1066** (after siege 1064).
/// </summary>
/// <remarks>
/// Mobius Interlude: <c>SkillList</c> on enter, <c>RequestMagicSkillUse</c>, fan-out <c>MagicSkillUse</c>.
/// Catalog ids come from Mobius CT0 XML via <c>data/skills.json</c>.
/// Layout: <c>docs/skill-v2-protocol.md</c>.
/// </remarks>
public static class SkillProtocol
{
    public const ushort UseRequest = 50;

    public const ushort List = 1065;
    public const ushort MagicSkillUse = 1066;

    public const string Unknown = "skill_unknown";
    public const string Passive = "skill_passive";
    public const string Reuse = "skill_reuse";
    public const string Mp = "skill_mp";
    /// <summary>
    /// Mobius SysMsg 23 NOT_ENOUGH_HP: the cast's <c>hpConsume</c> is at or above the caster's HP
    /// (Body To Mind 1157, Sacrifice 69, Touch of Life 341 …).
    /// </summary>
    public const string Hp = "skill_hp";
    /// <summary>
    /// Mobius <c>INCORRECT_ITEM_COUNT_2</c> + <c>abortCast</c> in <c>beginCast</c>: the skill's
    /// <c>itemConsumeId</c> is not in the bag when the cast starts (Death Spike's Cursed Bone, summon crystals).
    /// </summary>
    public const string ItemConsume = "not_enough_items";
    public const string Target = "skill_target";
    public const string Range = "skill_range";
    public const string Dead = "skill_dead";
    /// <summary>Player is silenced (Mobius mute / SILENCE abnormal).</summary>
    public const string Muted = "skill_muted";
    /// <summary>Attack skill is known but missing from skill-combat.json (no silent power stub).</summary>
    public const string NoCombat = "skill_no_combat";

    /// <summary>A datapack effect name is missing or uncataloged. The cast is refused.</summary>
    public const string EffectMissing = "skill_effect";

    /// <summary>
    /// Mobius <c>Skill.checkCondition</c> / <c>Creature.checkDoCastConditions</c> refuses with
    /// SystemMessage 113 ("cannot be used due to unsuitable terms") + ActionFailed. One code for every
    /// such refusal (cast conditions, consume items, fake death, force already at cap) so the client can
    /// tell a refused cast from a started one: the hero was never stopped, so its run must go on.
    /// </summary>
    public const string UnsuitableTerms = "skill_unsuitable_terms";
}
