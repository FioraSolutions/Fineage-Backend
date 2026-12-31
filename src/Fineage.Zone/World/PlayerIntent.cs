namespace Fineage.Zone.World;

/// <summary>
/// What a player is in the middle of doing (B11 in <c>docs/architecture/zone-simulation.md</c>): auto attack, approach,
/// pending pickup / talk / cast, queued move. It lives on the player entity, so the region that owns the player is
/// the only writer, from commands and its own stages.
/// </summary>
public sealed class PlayerIntent
{
    readonly ZoneEntity? _owner;
    int _autoAttackTargetId;
    int _approachTargetId;

    public PlayerIntent()
    {
    }

    internal PlayerIntent(ZoneEntity owner) => _owner = owner;

    /// <summary>Interlude-style auto attack: target kept swinging at until it dies or the player stops.</summary>
    public int AutoAttackTargetId
    {
        get => _autoAttackTargetId;
        set
        {
            if (value != _autoAttackTargetId)
                TraceChange("attack", _autoAttackTargetId, value);
            _autoAttackTargetId = value;
        }
    }

    /// <summary>
    /// Whether the queued auto-attack came from a Ctrl / force <c>AttackRequest</c>. Preserved through cast-wait so
    /// <see cref="ZoneWorldCombat.TickAutoAttack"/> does not upgrade a plain click to forced after the cast ends.
    /// </summary>
    public bool AutoAttackForced { get; set; }

    /// <summary>
    /// The Ctrl / white-player gate is checked on the incoming <c>AttackRequest</c>. Set when an approach or swing-wait
    /// began while the player was already casting (legacy path); cleared after one re-check at the first post-cast
    /// swing. Ongoing auto-attack swings do not re-run <see cref="ZoneWorld.NeedsForce"/>.
    /// </summary>
    public bool PendingForceRevalidate { get; set; }

    /// <summary>
    /// When the auto-attack re-checks an approach: arrival of the run to the target, or the end of a failed-approach
    /// backoff. Not the swing cadence: that is the attacker's <see cref="ZoneEntity.Attack"/> state.
    /// </summary>
    public long NextAutoAttackUnixMs { get; set; }

    /// <summary>
    /// <see cref="Combat.CombatTrace"/> <c>intent</c> line for a player's attack / approach target change, with the
    /// method that made it (Debug only: the stack walk is skipped when the trace is off).
    /// </summary>
    void TraceChange(string field, int from, int to)
    {
        if (!Combat.CombatTrace.Enabled || _owner is not { Kind: ZoneEntityKind.Player })
            return;
        string site = new System.Diagnostics.StackFrame(2, false).GetMethod()?.Name ?? "?";
        Combat.CombatTrace.Write("intent",
            ("obj", _owner.ObjectId), ("field", field), ("from", from), ("to", to), ("site", site));
    }

    /// <summary>
    /// Mobius AI_INTENTION_ATTACK + moveToPawn in flight: sticky approach. While now &lt; ApproachArriveUnixMs the
    /// pawn is running from (ApproachOriginX/Y) to (ApproachDestX/Y) toward target last seen at ApproachTargetX/Y.
    /// </summary>
    public int ApproachTargetId
    {
        get => _approachTargetId;
        set
        {
            if (value != _approachTargetId)
                TraceChange("approach", _approachTargetId, value);
            _approachTargetId = value;
        }
    }
    public long ApproachArriveUnixMs { get; set; }
    public int ApproachOriginX { get; set; }
    public int ApproachOriginY { get; set; }
    public int ApproachDestX { get; set; }
    public int ApproachDestY { get; set; }
    public int ApproachTargetX { get; set; }
    public int ApproachTargetY { get; set; }

    /// <summary>
    /// When the next attempt at this target may run. Set after an attempt ended without closing the distance (no route,
    /// or a move the geo clipped to nothing), and it doubles on each consecutive failure. Without it a pawn stuck behind
    /// a wall asks for a full A* on every tick, which is what took the shared pathfinding budget away from real chases.
    /// </summary>
    public long ApproachRetryAtUnixMs { get; set; }

    /// <summary>Consecutive failed attempts at <see cref="ApproachTargetId"/>; the driver of the backoff interval.</summary>
    public int ApproachAttempts { get; set; }

    public void ClearApproach()
    {
        ApproachTargetId = 0;
        ApproachArriveUnixMs = 0;
        ApproachRetryAtUnixMs = 0;
        ApproachAttempts = 0;
        PendingTalkNpcId = 0;
        PendingTalkAtUnixMs = 0;
        ActiveTalkNpcObjectId = 0;
    }

    /// <summary>Mobius AI_INTENTION_PICK_UP after moveToPawn: ground item to pick up once the run arrives.</summary>
    public int PendingPickupId { get; set; }
    public long PendingPickupAtUnixMs { get; set; }

    /// <summary>Mobius AI_INTENTION_INTERACT after moveToPawn: NPC to talk to once the run arrives.</summary>
    public int PendingTalkNpcId { get; set; }
    public long PendingTalkAtUnixMs { get; set; }

    /// <summary>NPC whose chat window is open for this player (0 = none). Walking routes pause only for these sessions.</summary>
    public int ActiveTalkNpcObjectId { get; set; }

    /// <summary>Mobius AI_INTENTION_CAST after moveToPawn: skill to fire once the server-driven approach arrives.</summary>
    public int PendingCastSkillId { get; set; }
    public int PendingCastTargetId { get; set; }
    public bool PendingCastCtrlPressed { get; set; }
    public long PendingCastAtUnixMs { get; set; }

    /// <summary>
    /// <see cref="ZoneEntity.WireGeneration"/> of <see cref="PendingCastTargetId"/> when the pending cast was queued,
    /// so a respawned NPC reusing the object id is rejected on arrival (aCis corpse identity).
    /// </summary>
    public uint PendingCastTargetWireGeneration { get; set; }

    /// <summary>Mobius saveNextIntention(MOVE_TO): move order received mid-cast, run when the cast ends.</summary>
    public Fineage.Protocol.MoveToMsg? QueuedMove { get; set; }

    /// <summary>Mobius RequestActionUse sit while moving: NextAction(EVT_ARRIVED) → sit on arrival.</summary>
    public bool SitOnArrive { get; set; }

    /// <summary>Mobius Wedding <c>goToLove</c> SoE cast before teleport.</summary>
    public int WeddingTeleportPartnerId { get; set; }
    public long WeddingTeleportAtUnixMs { get; set; }
}
