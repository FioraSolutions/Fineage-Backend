using Fineage.Protocol;

namespace Fineage.Zone.Skills;

/// <summary>
/// Pure Mobius skill-use prechecks (dead / mute / known / passive / reuse / MP).
/// World owns templates, casting queue, and combat path selection on the simulation thread.
/// </summary>
public static class SkillUseRules
{
    public static string? PrecheckError(
        bool dead,
        bool actionBlockedOrSilenced,
        int skillId,
        bool skillKnown,
        bool templateFound,
        bool passive,
        bool levelDataOk,
        bool onReuse,
        int curMp,
        int mpConsume,
        int curHp = 0,
        int hpConsume = 0)
    {
        if (dead)
            return SkillProtocol.Dead;
        if (actionBlockedOrSilenced)
            return SkillProtocol.Muted;
        if (skillId <= 0)
            return "bad_request";
        if (!skillKnown || !templateFound || !levelDataOk)
            return SkillProtocol.Unknown;
        if (passive)
            return SkillProtocol.Passive;
        if (onReuse)
            return SkillProtocol.Reuse;
        if (curMp < mpConsume)
            return SkillProtocol.Mp;
        // Mobius Creature.checkDoCastConditions: "Check if the caster has enough HP" ->
        // currentHp <= hpConsume -> NOT_ENOUGH_HP (23) + ActionFailed, the cast never starts.
        // Only skills that actually charge HP are gated (hpConsume 0 is a free cast).
        if (hpConsume > 0 && curHp <= hpConsume)
            return SkillProtocol.Hp;
        return null;
    }
}
