namespace Fineage.Protocol;

/// <summary>
/// Zone character actions (Mobius <c>RequestActionUse</c> slice). Request <b>51</b> after skills (<see cref="SkillProtocol.UseRequest"/>).
/// Replies <b>1067–1069</b> after skills (<see cref="SkillProtocol.MagicSkillUse"/>).
/// </summary>
/// <remarks>
/// Mobius Interlude: sit/stand and walk/run via action ids 0–1; social gestures (panel ids, translated to wire ids by InterludeSocialTable);
/// fan-out <c>ChangeWaitType</c>, <c>SocialAction</c>, movement mode on the actor.
/// Layout: <c>docs/action-v2-protocol.md</c>.
/// </remarks>
public static class ActionProtocol
{
    public const ushort Request = 51;

    public const ushort ChangeWaitType = 1067;
    public const ushort SocialAction = 1068;
    public const ushort ChangeMoveType = 1069;

    /// <summary>Mobius action table: Sit / Stand toggle.</summary>
    public const int SitStand = 0;

    /// <summary>Mobius action table: Walk / Run toggle.</summary>
    public const int WalkRun = 1;

    /// <summary>Panel Attack — same as <see cref="MsgType.AttackRequest"/>.</summary>
    public const int Attack = 2;

    /// <summary>Next hostile target in knownlist (Interlude short-range next target).</summary>
    public const int NextTarget = 4;

    /// <summary>Mount / dismount the summoned strider or wyvern (Mobius 38).</summary>
    public const int RideMount = MountProtocol.RideAction;

    /// <summary>Panel Social: Greeting (RequestActionUse id; wire id via <see cref="InterludeSocialTable"/>).</summary>
    public const int SocialGreeting = 12;

    /// <summary>Panel Social: Victory (RequestActionUse id).</summary>
    public const int SocialVictory = 13;

    /// <summary>Panel Social: Advance (RequestActionUse id).</summary>
    public const int SocialAdvance = 14;

    /// <summary>Panel Social: Dance (RequestActionUse id → wire 12).</summary>
    public const int SocialDance = 34;

    /// <summary>Interlude ActionWnd emotes (RequestActionUse id). The wire id comes from <see cref="InterludeSocialTable"/>.</summary>
    public static bool IsPanelSocial(int actionId) => InterludeSocialTable.IsPanelSocial(new RequestActionUseId(actionId));

    /// <summary>
    /// Mobius <c>Player.sitDown</c>/<c>standUp</c> schedule <c>SitDownTask</c>/<c>StandUpTask</c> at 2500 ms
    /// (<c>entity/actor/Player.java</c> sitDown/standUp). Until then the seat is locked and a stand keeps logical sitting.
    /// </summary>
    public const int SitTransitionMillis = 2500;

    /// <summary>Interlude <c>ChangeWaitType</c> wait type: sitting.</summary>
    public const int WaitSitting = 0;

    /// <summary>Interlude <c>ChangeWaitType</c> wait type: standing.</summary>
    public const int WaitStanding = 1;

    /// <summary>Interlude <c>ChangeWaitType.WT_START_FAKEDEATH</c>: drop into the death pose without dying.</summary>
    public const int WaitStartFakeDeath = 2;

    /// <summary>Interlude <c>ChangeWaitType.WT_STOP_FAKEDEATH</c>: get back up (paired with <c>Revive</c>).</summary>
    public const int WaitStopFakeDeath = 3;

    public const string Dead = "action_dead";
    /// <summary>Player cannot move (sleep/root/stun/paralyze).</summary>
    public const string Immobilized = "action_immobilized";
    public const string Blocked = "action_blocked";

    /// <summary>Player is finishing a client-local teleport (<c>ClientTeleportPending</c>).</summary>
    public const string TeleportPending = "teleport_pending";
    public const string Sitting = "action_sitting";
    public const string Unknown = "action_unknown";
    public const string Unsupported = "action_unsupported";
}
