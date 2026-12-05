namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>
    /// Mobius <c>Attackable</c> instance types: take HP damage, build hate, and swing back.
    /// Folk / Merchant / Trainer / Teleporter / … extend <c>Npc</c> only — <c>FolkStatus.reduceHp</c>
    /// is a no-op and they never retaliate. A castle <c>Artefact</c> is sealed with skill 246, never hit. Do <b>not</b> use the XML <c>attackable</c> flag alone when
    /// <paramref name="npcType"/> is set: town Guards ship with <c>attackable=false</c> but still fight.
    /// </summary>
    public static bool IsCombatNpcType(string? npcType)
    {
        if (string.IsNullOrEmpty(npcType))
            return false;
        return npcType switch
        {
            "Monster" or "Guard" or "Defender" or "FriendlyMob"
                or "RaidBoss" or "GrandBoss"
                or "FestivalMonster" or "RiftInvader" or "SepulcherMonster"
                or "FeedableBeast" or "Chest" or "TamedBeast"
                or "Pet" or "Servitor" => true,
            _ => false
        };
    }

    /// <summary>
    /// Combat HP/hate gate. Prefer typed hierarchy; when type is missing (hand-built smoke
    /// <c>SpawnNpcDefinition</c>), fall back to the Attackable flag so Gremlins still die.
    /// </summary>
    public static bool TakesNpcCombatDamage(string? npcType, bool attackable) =>
        string.IsNullOrEmpty(npcType) ? attackable : IsCombatNpcType(npcType);

    /// <summary>
    /// Mobius <c>WorldObject.isMonster()</c>: only the <c>Monster</c> subtree answers true —
    /// <c>Monster</c> plus its children (<c>Chest</c>, <c>FeedableBeast</c>/<c>TamedBeast</c>,
    /// <c>FestivalMonster</c>, <c>GrandBoss</c>, <c>RaidBoss</c>, <c>RiftInvader</c>, <c>SepulcherMonster</c>,
    /// <c>ControllableMob</c>, <c>EventMonster</c>). A <c>Guard</c> / <c>Defender</c> / <c>FriendlyMob</c> is an
    /// <c>Attackable</c> but <b>not</b> a monster, and a pet / servitor is a <c>Summon</c> (a <c>Playable</c>),
    /// never a monster either.
    /// </summary>
    public static bool IsMonsterNpcType(string? npcType) =>
        npcType is "Monster" or "Chest" or "FeedableBeast" or "TamedBeast" or "FestivalMonster"
            or "GrandBoss" or "RaidBoss" or "RiftInvader" or "SepulcherMonster" or "ControllableMob" or "EventMonster";

    /// <summary>
    /// Mobius <c>Attackable.isAttackable()</c>: the typed NPCs that take hate and HP damage. Pets and servitors
    /// take damage too (<see cref="IsCombatNpcType"/>) but are <c>Summon</c> instances, so <c>isAttackable()</c>
    /// is false for them — that difference is what decides whether a positive skill flags its caster.
    /// </summary>
    public static bool IsAttackableNpcType(string? npcType) =>
        IsCombatNpcType(npcType) && npcType is not ("Pet" or "Servitor");
}
