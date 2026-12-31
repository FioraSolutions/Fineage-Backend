namespace Fineage.Zone.Combat;

/// <summary>
/// Cast in flight. Mobius attack skills (<see cref="Combat"/> set) compute damage at hitTime (onMagicHitTimer);
/// non-damage skills carry <see cref="Apply"/> (buff / debuff / heal / spoil effect) run at hitTime after the launch checks.
/// </summary>
public sealed record PendingSkillHit(int TargetId, int Damage, long DueUnixMs, SkillCombatData? Combat = null, int Level = 0)
{
    public int SkillId { get; init; }
    /// <summary>Mobius isMagic of the skill (0 physical, 1 magic, 2 static) for non-combat casts.</summary>
    public int MagicType { get; init; }
    /// <summary>
    /// Mobius <c>hpConsume</c> of the cast, still to be paid. Mobius takes it inside <c>onMagicHitTimer</c>, in the same
    /// step that runs the skill's own effect (Body To Mind 1157 pays HP and restores MP as one hit), never at cast start.
    /// An aborted cast therefore costs no HP.
    /// </summary>
    public int HpConsume { get; init; }
    /// <summary>Escape range checked at launch (≤ 0 = none, e.g. self).</summary>
    public int EscapeRange { get; init; }
    /// <summary>Target must be a live NPC (bad skills) or a live player (friendly skills).</summary>
    public bool TargetIsNpc { get; init; }

    /// <summary>Resurrection / corpse skills: deferred effect must land on a dead player (Mobius PC_BODY).</summary>
    public bool AllowDeadTarget { get; init; }
    /// <summary>ZoneWorld-owned effect delegate (target, now, outbound) run at hitTime.</summary>
    public Delegate? Apply { get; init; }

    /// <summary>
    /// Mobius <c>beginCast</c> took <c>mpInitialConsume</c> through the normal skill-cast economy (not a free item / 0-mp template).
    /// When set, <c>onMagicHitTimer</c> may charge launch <c>mpConsume</c>.
    /// </summary>
    public bool ChargeLaunchMp { get; init; }

    /// <summary>
    /// Spirit charge read at effect resolution (0 = none charged). −1 = this path does not spend spiritshots.
    /// </summary>
    public int SpiritshotAtEffect { get; init; } = -1;

    /// <summary>Corpse primary wire generation captured at cast start (area corpse mob re-check at hit).</summary>
    public uint TargetWireGeneration { get; init; }
}
