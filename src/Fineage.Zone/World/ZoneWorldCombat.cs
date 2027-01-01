using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Security.Gameplay;
using Fineage.Zone.Combat;
using Fineage.Zone.Drops;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    public Task<string?> TrySelectTargetAsync(ZoneSession session, int targetObjectId, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");

        string? error = TrySelectTarget(session, targetObjectId);
        return Task.FromResult<string?>(error);
    }

    public Task<string?> TryCancelTargetAsync(ZoneSession session, CancellationToken ct) =>
        TryCancelTargetAsync(session, unselect: false, ct);

    public Task<string?> TryCancelTargetAsync(ZoneSession session, bool unselect, CancellationToken ct)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");

        if (!_byId.TryGetValue(session.ObjectId, out var player))
            return Task.FromResult<string?>("world");

        long now = NowUnixMs();
        if (unselect)
        {
            // Mobius RequestTargetCanceld (_unselect != 0): clear the selection only; never abort an active cast.
            if (session.SelectedTargetId == 0)
                return Task.FromResult<string?>(null);
            ClearPlayerTargetSelection(session, player);
            return Task.FromResult<string?>(null);
        }

        // Escape (_unselect == 0): abort only while canAbortCast; after the hit moment only the target drops.
        if (CanAbortCastFromEscape(player, now))
        {
            AbortCast(player, "escape", notify: true);
            return Task.FromResult<string?>(null);
        }

        ClearPlayerTargetSelection(session, player);
        return Task.FromResult<string?>(null);
    }

    void ClearPlayerTargetSelection(ZoneSession session, ZoneEntity player)
    {
        int previous = session.SelectedTargetId;
        session.SelectedTargetId = 0;
        AbortAttack(player, "target-cancel");
        NetBridge?.FanoutTargetUnselected([session.ObjectId], previous);
        if (previous != 0)
        {
            var peers = PeerWatchers(player.ObjectId);
            if (peers.Count > 0)
                NetBridge?.FanoutTargetUnselected(peers, previous, selectorObjectId: player.ObjectId);
        }
    }

    /// <param name="forced">
    /// Ctrl / force-attack from the client (<c>AttackRequest.Forced</c>). Legacy clients that do not send it are
    /// treated as forced, which is what AttackRequest meant before the field existed.
    /// </param>
    public Task<string?> TryAttackAsync(ZoneSession session, int targetObjectId, CancellationToken ct, bool forced = true)
    {
        if (!IsLive(session))
            return Task.FromResult<string?>("world");
        return Task.FromResult(RequestAttack(session, targetObjectId, forced));
    }

    /// <summary>
    /// RequestAttack / the Attack action: Mobius <c>setIntention(ATTACK)</c> + <c>onIntentionAttack</c>. The
    /// intention is kept unless the attack is refused; whether the swing starts now, after the run to the target or
    /// at the end of the swing in flight is decided by <see cref="TryAttack"/> alone.
    /// </summary>
    string? RequestAttack(ZoneSession session, int targetObjectId, bool forced)
    {
        if (!_byId.TryGetValue(session.ObjectId, out var player))
            return "world";
        if (RefuseIfClientTeleportPending(player) is { } teleportPending)
            return teleportPending;
        var intent = player.Intent;
        long now0 = NowUnixMs();
        int requested = targetObjectId > 0 ? targetObjectId : session.SelectedTargetId;
        if (CombatTrace.Enabled)
            CombatTrace.Write("combat.req",
                ("t", now0), ("atk", session.ObjectId), ("tgt", requested), ("forced", forced),
                ("alreadySwinging", player.Attack.IsAttackingNow(now0)), ("nextSwing", player.Attack.SwingEndUnixMs));
        // Mobius AttackRequest.java (CT0 e4b90cdf): when the creature is not already selected, `target.onAction` runs
        // (select only), including while casting — switching target is allowed; setIntentionAttack still refuses until
        // the cast ends. While a queued auto-attack is active, an explicit object id is an attack order on that
        // target, not a first click select.
        bool mobiusSelectOnly = targetObjectId > 0
            && session.SelectedTargetId != targetObjectId
            && player.Intent.AutoAttackTargetId == 0
            && !player.Attack.IsAttackingNow(now0);
        if (mobiusSelectOnly)
        {
            if (!_byId.TryGetValue(targetObjectId, out _))
                return "attack";
            return TrySelectTarget(session, targetObjectId);
        }

        bool wasCasting = player.CastingUntilMs > now0;
        int attackTargetId = targetObjectId > 0 ? targetObjectId : session.SelectedTargetId;
        var outcome = TryAttack(session, targetObjectId, forced, checkForceGate: true);
        switch (outcome.Kind)
        {
            case AttackOutcomeKind.Refused:
                PublishAttackRefused(session, player, attackTargetId, forced);
                return outcome.Error;
            case AttackOutcomeKind.Approaching:
                intent.QueuedMove = null;
                // Mobius onEvtArrived -> doAttack: the first swing on arrival.
                intent.AutoAttackForced = forced;
                intent.AutoAttackTargetId = session.SelectedTargetId;
                intent.NextAutoAttackUnixMs = outcome.ReadyUnixMs;
                intent.PendingForceRevalidate = wasCasting;
                RecordBehavioralAttack(session, session.SelectedTargetId);
                return null;
            case AttackOutcomeKind.Swung:
                RecordBehavioralAttack(session, session.SelectedTargetId);
                intent.QueuedMove = null;
                intent.AutoAttackForced = forced;
                intent.AutoAttackTargetId = session.SelectedTargetId;
                intent.NextAutoAttackUnixMs = 0;
                intent.PendingForceRevalidate = false;
                return null;
            case AttackOutcomeKind.Waiting:
                // A newer attack order replaces a move saved during this swing (latest click wins; Mobius keeps
                // _savedMoveTo here, which made "click ground, then click the mob" run off at the swing end).
                intent.QueuedMove = null;
                intent.AutoAttackForced = forced;
                intent.AutoAttackTargetId = session.SelectedTargetId;
                intent.NextAutoAttackUnixMs = 0;
                intent.PendingForceRevalidate = wasCasting;
                return null;
            default:
                throw new InvalidOperationException($"Unknown attack outcome {outcome.Kind}.");
        }
    }

    string? TrySelectTarget(ZoneSession session, int targetObjectId)
    {
        if (!_byId.TryGetValue(session.ObjectId, out var player))
            return "world";

        // Mobius Action: missing / not visible object → ActionFailed, not a protocol Reject.
        // Returning null here keeps the previous selection and avoids client "[Net] zone reject target".
        if (!_byId.TryGetValue(targetObjectId, out var target))
            return null;

        // Interlude: click own pawn → target self (AOI never lists the observer).
        if (targetObjectId == session.ObjectId)
        {
            if (player.Dead || player.CurHp <= 0)
                return null;

            // Own pawn: the client already draws itself; Mobius sends colour 0 with no HP block and Net has no
            // self-target frame, so nothing is fanned.
            session.SelectedTargetId = targetObjectId;
            return null;
        }

        // Mobius NpcAction.setTarget accepts dead creatures (attack is gated separately).
        // Mobius ItemAction also targets ground drops before pickup — rejecting them with "target"
        // was the reject spam after inventory drops.
        if (target.Kind is not (ZoneEntityKind.Npc or ZoneEntityKind.Player or ZoneEntityKind.GroundItem))
            return null;
        if (!VisibleTo(session.ObjectId, targetObjectId))
            return null;

        bool sameTarget = session.SelectedTargetId == targetObjectId;
        session.SelectedTargetId = targetObjectId;
        if (sameTarget)
        {
            // Mobius does not broadcast TargetSelected toKnownPlayers again for an unchanged id.
            // Interlude Net still refreshes self MyTargetSelected + target-window HP on re-click (Mobius may
            // ValidateLocation instead) — intentional client parity gap; peers are not spammed.
            PublishTargetSelection(session, player, target, broadcastPeers: false);
            return null;
        }

        PublishTargetSelection(session, player, target);
        return null;
    }

    /// <summary>
    /// Mobius <c>Player.setTarget</c>: a click on a creature is answered with the nameplate colour
    /// (<c>MyTargetSelected</c>, colour 0 for anything the player cannot auto-attack) and the target's HP for the
    /// target window (<c>StatusUpdate</c> MAX_HP + CUR_HP). Peers also learn what this player is aiming at
    /// (<c>TargetSelected</c> broadcast), so a nearby client can show the aim marker.
    /// </summary>
    void PublishTargetSelection(ZoneSession session, ZoneEntity player, ZoneEntity target, bool broadcastPeers = true,
        bool refreshTargetWindow = true)
    {
        bool creature = target.Kind is ZoneEntityKind.Npc or ZoneEntityKind.Player;
        int colour = creature
            ? InterludeStatus.TargetColor(player.Level, target.Level, IsAutoAttackable(player, target))
            : 0;

        if (NetBridge == null)
            return;

        int[] self = [player.ObjectId];
        if (creature && refreshTargetWindow)
        {
            NetBridge.FanoutStatusUpdate(self, new StatusUpdateMsg
            {
                ObjectId = target.ObjectId,
                WireGeneration = RequireWireGeneration(target),
                AttributeIds = [InterludeStatus.MaxHp, InterludeStatus.CurHp],
                Values = [target.MaxHp, target.CurHp]
            });
            // Mobius PartySpelled on setTarget — TargetStatus icons (debuffs + spoil mark).
            if (target.Abnormals.Count > 0 || target.SpoilerObjectId != 0)
                NetBridge.FanoutAbnormalStatusUpdate(self, AbnormalFor(target));
        }

        // Net has no MyTargetSelected opcode: TargetSelected (0x030F) is its self-side mirror (selector 0 + colour).
        // Mobius Broadcast.toKnownPlayers(TargetSelected(selector, target, xyz)) for peers.
        NetBridge.FanoutTargetSelected(self, target.ObjectId, colour);
        if (!broadcastPeers)
            return;
        var peers = PeerWatchers(player.ObjectId);
        if (peers.Count > 0)
        {
            NetBridge.FanoutTargetSelected(
                peers,
                target.ObjectId,
                colorHint: 0,
                selectorObjectId: player.ObjectId,
                x: player.X,
                y: player.Y,
                z: player.Z);
        }
    }

    /// <summary>
    /// Mobius <c>Player.setTarget</c> from combat/skill flows: keep <see cref="ZoneSession.SelectedTargetId"/> in
    /// sync and fan <c>TargetSelected</c> when the id actually changes so auto-attack and the client agree.
    /// </summary>
    void SetPlayerCombatTarget(ZoneSession session, ZoneEntity player, ZoneEntity target)
    {
        if (target.ObjectId == session.ObjectId)
        {
            session.SelectedTargetId = target.ObjectId;
            return;
        }
        if (session.SelectedTargetId == target.ObjectId)
        {
            PublishTargetSelection(session, player, target, broadcastPeers: false, refreshTargetWindow: false);
            return;
        }
        session.SelectedTargetId = target.ObjectId;
        PublishTargetSelection(session, player, target);
    }

    void PublishAttackRefused(ZoneSession session, ZoneEntity player, int targetObjectId, bool forced)
    {
        if (targetObjectId <= 0 || NetBridge == null)
            return;
        NetBridge.FanoutAttackRefused([player.ObjectId], new AttackRefusedNetMsg
        {
            TargetObjectId = targetObjectId,
            Forced = (byte)(forced ? 1 : 0),
            AttackActive = (byte)(player.Intent.AutoAttackTargetId == targetObjectId ? 1 : 0)
        });
    }

    /// <summary>AOI watchers of <paramref name="subjectId"/> excluding the subject (Mobius toKnownPlayers).</summary>
    List<int> PeerWatchers(int subjectId)
    {
        var peers = CopyNetWatcherIds(subjectId);
        peers.Remove(subjectId);
        return peers;
    }

    /// <summary>
    /// Mobius <c>Creature.isAutoAttackable(Player)</c> for the entities this zone carries: NPCs follow their
    /// template flag; a player is hostile (coloured nameplate) when PvP-flagged, carrying karma or both stand in a
    /// PVP zone, and never when in the viewer's party (<see cref="PlayerAutoAttackable"/>). Everything else is
    /// white (colour 0). Ctrl-attack of a white player is still allowed via <see cref="IsAttackable"/>.
    /// </summary>
    bool IsAutoAttackable(ZoneEntity viewer, ZoneEntity target) =>
        target.Kind switch
        {
            ZoneEntityKind.Npc when target.Summon != null =>
                OwnerOf(target) is { } owner && !ReferenceEquals(owner, viewer) && PlayerAutoAttackable(viewer, owner),
            ZoneEntityKind.Npc => target.Attackable,
            ZoneEntityKind.Player => PlayerAutoAttackable(viewer, target),
            _ => false
        };

    /// <summary>
    /// Mobius attack gate for an explicit AttackRequest: another living player is always swingable
    /// (peace zones not imported); any living NPC is swingable because AttackRequest is only sent when
    /// the client intends to force-attack (ctrl / attack hotkey). Accidental merchant clicks stay on
    /// the talk path and never reach here. Attacking a white player raises the attacker's PvP flag.
    /// </summary>
    static bool IsAttackable(ZoneEntity attacker, ZoneEntity target)
    {
        if (target.Dead || target.CurHp <= 0)
            return false;
        return target.Kind switch
        {
            ZoneEntityKind.Npc => true,
            ZoneEntityKind.Player => !ReferenceEquals(attacker, target),
            _ => false
        };
    }

    /// <summary>Mobius <c>PlayableAI</c> blessing / karma / cursed-weapon gate. Sends SysMsg 144 and refuses the swing or bad cast.</summary>
    bool HostilePlayableRefused(ZoneSession session, ZoneEntity attacker, ZoneEntity target, bool badSkill)
    {
        target = CreditOf(target);
        if (OlympiadTargetRefused(attacker, target) || DuelTargetRefused(attacker, target))
        {
            IncorrectTarget(session);
            return true;
        }
        if (DuelFoes(attacker, target))
            return false;
        if (!PlayableAttackRules.Refused(
                attacker.Kind == ZoneEntityKind.Player && target.Kind == ZoneEntityKind.Player,
                attacker.Level, target.Level, attacker.Karma, target.Karma,
                HasBlessing(attacker), HasBlessing(target),
                WieldsCursedWeapon(attacker), WieldsCursedWeapon(target),
                badSkill,
                targetInPvp: target.InstanceId != 0 || Pvp.Contains(target.X, target.Y, target.Z)
                    || InActiveSiegePvp(target.X, target.Y, target.Z)))
            return false;
        IncorrectTarget(session);
        return true;
    }

    /// <summary>
    /// Blessing of Protection is the <c>ProtectionBlessing</c> effect on a live abnormal.
    /// The skill id is not the gate: a catalog row without that effect name does not protect.
    /// </summary>
    bool HasBlessing(ZoneEntity entity) =>
        HasEffectAbnormal(entity, PlayableAttackRules.ProtectionBlessingEffect);

    /// <summary>Test hook: the PlayableAI blessing gate using the live effect, not a skill id.</summary>
    internal bool ProtectionBlessingRefusesAttack(ZoneEntity attacker, ZoneEntity target) =>
        PlayableAttackRules.Refused(
            bothPlayers: true,
            attacker.Level, target.Level, attacker.Karma, target.Karma,
            HasBlessing(attacker), HasBlessing(target),
            attackerCursed: false, targetCursed: false, badSkill: false);

    public const int SysMsgPeaceTarget = 85;
    public const int SysMsgEnteredCombatZone = 283;
    public const int SysMsgLeftCombatZone = 284;
    public const int SysMsgFishingPole = 1472;
    public const int SysMsgSiegeFriend = 2158;

    /// <summary>Mobius <c>ArenaZone</c> onEnter/onExit: SysMsg 283/284 when a player crosses the polygon.</summary>
    void TickArenaZones()
    {
        foreach (var player in Players())
        {
            if (player.Session == null)
                continue;
            bool inside = Pvp.Contains(player.X, player.Y, player.Z)
                || InActiveSiegePvp(player.X, player.Y, player.Z);
            if (inside == player.InArena)
                continue;
            player.InArena = inside;
            ShotNotice(player.Session, inside ? SysMsgEnteredCombatZone : SysMsgLeftCombatZone,
                inside ? "You have entered a combat zone." : "You have left a combat zone.");
        }
    }

    /// <summary>
    /// Mobius <c>isInsidePeaceZone</c>: both playable, and either stands in a peace zone.
    /// Karma does not bypass (AltKarmaPlayerCanBeKilledInPeaceZone is false). Olympiad instances do.
    /// <c>doAttack</c> refuses the swing with no system message. Bad skills send SysMsg 85
    /// (<paramref name="notify"/>). A melee swing stays silent: the attack packet has no Ctrl bit,
    /// so a forced attack cannot be told apart from a normal one.
    /// </summary>
    bool PeacePlayableRefused(ZoneSession session, ZoneEntity attacker, ZoneEntity target, bool notify = true)
    {
        // Mobius Creature.isInsidePeaceZone(attacker, target) resolves both sides through getActingPlayer(), so a
        // master and their own summon collapse into a single player. A player is never a third party to their own
        // pet/servitor, so the polygon gate must not answer for that pair — otherwise a master standing in the
        // starter-village peace polygon can never hit their own summon, which is exactly what the playtest hit.
        var attackerPc = CreditOf(attacker);
        var targetPc = CreditOf(target);
        if (ReferenceEquals(attackerPc, targetPc))
            return false;
        attacker = attackerPc;
        target = targetPc;
        if (attacker.Kind != ZoneEntityKind.Player || target.Kind != ZoneEntityKind.Player)
            return false;
        if (attacker.InstanceId != 0 || _admin.AllowPeaceAttack(attacker))
            return false;
        if (!Peace.Contains(attacker.X, attacker.Y, attacker.Z) && !Peace.Contains(target.X, target.Y, target.Z))
            return false;
        if (notify)
            ShotNotice(session, SysMsgPeaceTarget, "You may not attack this target in a peaceful zone.");
        return true;
    }

    /// <summary>Castle id when this point is inside a siege polygon whose siege is running, else 0.</summary>
    internal int ActiveSiegeCastle(int x, int y, int z)
    {
        int castleId = SiegeAreas.CastleAt(x, y, z);
        if (castleId <= 0)
            return 0;
        var castle = _siege.ReadBoard.Find(castleId);
        return castle != null && castle.InProgress ? castleId : 0;
    }

    bool InActiveSiegePvp(int x, int y, int z) => ActiveSiegeCastle(x, y, z) > 0;

    /// <summary>
    /// Mobius <c>Player.isSiegeFriend</c> on the pinned CT_0 source
    /// (<c>5c019037</c>, <c>entity/actor/Player.java:1558-1599</c>):
    /// <code>
    /// if (_siegeState == 0 || !isInsideZone(ZoneId.SIEGE)) return false;
    /// Castle castle = CastleManager.getCastleById(_siegeSide);
    /// if (castle == null) return false;
    /// Player targetPlayer = target.asPlayer();
    /// if (targetPlayer == null || targetPlayer == this) return false;
    /// if (targetPlayer.siegeSide != _siegeSide || _siegeState != targetPlayer.siegeState) return false;
    /// if (_siegeState == 1) {
    ///     if (!castle.isFirstMidVictory() &amp;&amp; (_siegeState == targetPlayer.getSiegeState())) return true;
    ///     return castle.getOwner() == null;
    /// }
    /// return true;                                      // both defenders
    /// </code>
    /// The pinned source orders it differently from the old local copy: the castle lookup and the "is the target a
    /// player / not me" checks come first, and the mid-victory shortcut sits <em>inside</em> the attacker branch,
    /// after the same-side test. Behaviour is the same truth table.
    /// <para>
    /// Truth table for two players of the same running siege, attacker inside the siege polygon: pre-mid attacker ×
    /// attacker → friends; defender × defender → friends for the whole siege; post-mid attacker × attacker → friends
    /// only while the castle has no owner; attacker × defender → never friends at any stage. A clan with no siege
    /// registration is never a friend, and nobody outside the polygon is.
    /// </para>
    /// <c>asPlayer()</c> means a summon is never judged: only Player × Player.
    /// </summary>
    bool SiegeFriendRefused(ZoneSession session, ZoneEntity attacker, ZoneEntity target)
    {
        if (attacker.Kind != ZoneEntityKind.Player || target.Kind != ZoneEntityKind.Player)
            return false;
        if (ReferenceEquals(attacker, target))
            return false;
        // Mobius: !isInsideZone(SIEGE) → not friends. Any running siege polygon counts.
        if (ActiveSiegeCastle(attacker.X, attacker.Y, attacker.Z) <= 0)
            return false;
        // Mobius _siegeSide: the castle whose running siege the player's clan is registered on.
        int castleId = RegisteredSiegeSide(attacker.ClanId);
        if (castleId <= 0)
            return false;
        var castle = _siege.ReadBoard.Find(castleId);
        if (castle == null)
            return false;
        int state = SiegeSide(attacker.ClanId, castleId);
        int other = SiegeSide(target.ClanId, castleId);
        if (state == 0 || other != state)
            return false;
        if (state == SiegeProtocol.StateAttacker)
        {
            if (!castle.FirstMidVictory)
                return RefuseSiegeFriend(session);
            if (castle.OwnerClanId == 0)
                return RefuseSiegeFriend(session);
            return false;
        }
        // Both are defenders (the owner clan counts as one): friends for the whole siege.
        return RefuseSiegeFriend(session);
    }

    bool RefuseSiegeFriend(ZoneSession session)
    {
        ShotNotice(session, SysMsgSiegeFriend,
            "Force attack is impossible against a temporary allied member during a siege.");
        return true;
    }

    /// <summary>Mobius <c>_siegeSide</c>: the castle whose running siege this clan is registered on, else 0.</summary>
    internal int RegisteredSiegeSide(int clanId)
    {
        if (clanId <= 0)
            return 0;
        foreach (var castle in _siege.ReadBoard.Castles)
        {
            if (castle.InProgress && SiegeSide(clanId, castle.Id) != 0)
                return castle.Id;
        }

        return 0;
    }

    /// <summary>0 outside the fight, 1 attacker, 2 defender. Owner clan counts as a defender.</summary>
    int SiegeSide(int clanId, int castleId)
    {
        if (clanId <= 0)
            return 0;
        var castle = _siege.ReadBoard.Find(castleId);
        if (castle == null || !castle.InProgress)
            return 0;
        if (castle.OwnerClanId == clanId)
            return 2;
        foreach (var row in castle.Registrations)
        {
            if (row.ClanId != clanId)
                continue;
            if (row.Side == SiegeProtocol.Attacker)
                return 1;
            if (row.Side == SiegeProtocol.Defender)
                return 2;
        }
        return 0;
    }

    /// <summary>
    /// Interlude RequestAttack: in range -> swing; out of range -> server moveToPawn (run to the target,
    /// MoveToAck to self + watchers) and the swing fires from <see cref="TickAutoAttack"/> on arrival.
    /// The outcome says what happened: swung, approaching (arrival time), waiting for the swing in flight or a cast
    /// (when it ends), or refused (with the error to reject the request with, or none for a plain ActionFailed).
    /// <paramref name="advanceMoves"/> is false from the auto-attack region body, where the movement stages
    /// already settled every mover at this tick and a real advance would relocate inside a body.
    /// </summary>
    AttackOutcome TryAttack(ZoneSession session, int requestedTargetId, bool forced, bool advanceMoves = true,
        bool checkForceGate = true)
    {
        if (!_byId.TryGetValue(session.ObjectId, out var player) || player.Session == null)
            return AttackOutcome.Refused("world");
        if (player.Dead)
            return AttackOutcome.Refused(InventoryProtocol.Dead);
        // Mobius Creature.isAttackDisabled → isAlikeDead (Player.isAlikeDead includes _isFakeDeath): a prone pawn does
        // not swing; only the sit action, incoming damage or death bring it up.
        if (player.FakeDeath)
        {
            return AttackOutcome.Refused();
        }
        if (RefuseIfClientTeleportPending(player) is { } teleportPending)
            return AttackOutcome.Refused(teleportPending);
        ClearSpawnProtectionOnPlayerAction(player);
        if (BlocksAttackWhileMounted(player))
        {
            return AttackOutcome.Refused();
        }
        // Mobius onIntentionAttack: sitting, stunned, sleeping, paralyzed, or physically muted → ActionFailed.
        if (player.Sitting || IsActionBlocked(player) || IsPhysicallyMuted(player))
        {
            return AttackOutcome.Refused();
        }
        // A new attack replaces AI_INTENTION_INTERACT.
        player.Intent.PendingTalkNpcId = 0;
        player.Intent.PendingTalkAtUnixMs = 0;
        EndNpcTalkSession(player);

        int targetId = requestedTargetId > 0 ? requestedTargetId : session.SelectedTargetId;
        if (targetId <= 0)
            return AttackOutcome.Refused("attack");

        if (!_byId.TryGetValue(targetId, out var target))
            return AttackOutcome.Refused("attack");
        if (!IsAttackable(player, target))
            return AttackOutcome.Refused("attack");
        // Mobius Summon.isAutoAttackable answers false for the owner's own summon (Creature.java
        // isAutoAttackable → false, SummonAction "if (player == owner)"), so a plain click only targets it.
        // AttackRequest.onForcedAttack has no owner check: Ctrl (forced) starts the swing. Refusing even the
        // forced request made a master unable to hit their own pet/servitor at all.
        if (checkForceGate)
        {
            if (target.Summon?.OwnerObjectId == player.ObjectId && !forced)
                return AttackOutcome.Refused();
        }
        // Mobius Creature.doAttack (entity/actor/Creature.java:1020 on the pinned CT_0) checks
        // getActingPlayer().isSiegeFriend(target) before the peace and LOS gates. The melee path never consults
        // isAutoAttackable to decide, so both a plain click and a Ctrl click on a siege ally are answered with
        // SysMsg 2158 and no approach.
        if (SiegeFriendRefused(session, player, target))
        {
            return AttackOutcome.Refused();
        }
        // Mobius onForcedAttack vs isAutoAttackable: a white player or a party mate needs Ctrl. Without it the
        // request is answered with ActionFailed only — no swing, no approach, no system message. Running
        // auto-attack swings skip this gate so a legal fight is not aborted when the target's PvP flag expires.
        if (checkForceGate && !forced && NeedsForce(player, target))
        {
            return AttackOutcome.Refused();
        }
        if (HostilePlayableRefused(session, player, target, badSkill: false))
        {
            return AttackOutcome.Refused();
        }
        if (!VisibleTo(player.ObjectId, targetId))
            return AttackOutcome.Refused("attack");
        // Mobius CreatureAI.setIntentionAttack: isCastingNow → clientActionFailed, intention not changed.
        // Pre-existing auto-attack waits in TickAutoAttack (!IsCasting); Waiting here is only for isAttackingNow.
        if (player.CastingUntilMs > NowUnixMs())
            return AttackOutcome.Refused();
        long nowMove = NowUnixMs();
        if (advanceMoves)
        {
            AdvanceMove(player, nowMove);
            if (target.MoveActive)
                AdvanceMove(target, nowMove);
        }
        else
        {
            AdvanceMoveSettled(player, nowMove);
            if (target.MoveActive)
                AdvanceMoveSettled(target, nowMove);
        }
        ReconcileKnownlistAfterCommandAdvance(player);
        var armed = PlayerStats(player);
        // Mobius doAttack: isAttackWeapon false (datapack: the six fishing rods) refuses the swing unless GM.
        if (armed.Weapon == Fineage.Game.WeaponType.FishingRod && !_admin.AllowPeaceAttack(player))
        {
            ShotNotice(session, SysMsgFishingPole,
                "You look oddly at the fishing pole in disbelief and realize that you can't attack anything with this.");
            return AttackOutcome.Refused();
        }
        if (SiegeFriendRefused(session, player, target))
        {
            return AttackOutcome.Refused();
        }
        if (PeacePlayableRefused(session, player, target, notify: false))
        {
            return AttackOutcome.Refused();
        }
        if (!ZoneCombat.Within(player.X, player.Y, target.X, target.Y, PlayerReach(player, target)))
        {
            int reach = PlayerReach(player, target);
            int dist = ZoneCombat.DistanceXy(player.X, player.Y, target.X, target.Y);
            if (dist > GameplayCombatGuard.MaxLegitimateEngageDistance)
            {
                EvaluateGameplayCombatSecurity(session, targetId, dist, reach, approachFailed: false);
                return AttackOutcome.Refused("attack");
            }

            long approachMs = ApproachTarget(player, target, reach);
            if (approachMs < 0)
            {
                EvaluateGameplayCombatSecurity(session, targetId, dist, reach, approachFailed: true);
                return AttackOutcome.Refused("attack");
            }

            if (requestedTargetId > 0)
                SetPlayerCombatTarget(session, player, target);
            return AttackOutcome.Approaching(NowUnixMs() + approachMs);
        }
        if (player.MoveActive)
        {
            // Mobius stopMove before doAttack: in reach -> stop the run and swing from here (no slide past the target).
            StopForAttack(player, session);
        }
        player.Intent.ClearApproach();
        // Mobius Creature.doAttack: no LOS → SysMsg 181 "Cannot see target.", intention ACTIVE, ActionFailed.
        if (!CanSeeTarget(player, target))
        {
            CannotSeeTarget(session);
            return AttackOutcome.Refused();
        }
        // Mobius doAttack / onIntentionAttack: while isAttackingNow (attackEndTime > now) no new swing starts; the
        // attack intention is kept and the ready-to-act timer swings at the end of the running one.
        long swingGate = NowUnixMs();
        if (!CanStartSwing(player, swingGate))
        {
            if (CombatTrace.Enabled)
                CombatTrace.Write("combat.swing.wait",
                    ("t", swingGate), ("atk", player.ObjectId), ("tgt", targetId), ("attackEnd", player.Attack.SwingEndUnixMs),
                    ("waitMs", player.Attack.SwingEndUnixMs - swingGate));
            if (requestedTargetId > 0)
                SetPlayerCombatTarget(session, player, target);
            return AttackOutcome.Waiting(player.Attack.SwingEndUnixMs);
        }

        if (requestedTargetId > 0)
            SetPlayerCombatTarget(session, player, target);

        var ps = PlayerStats(player);
        // Mobius doAttack: a bow fires only with an arrow of the matching grade equipped; the arrow is spent on the
        // shot itself (hit or miss) — Creature.canUseRangeWeapon -> checkAndEquipArrows, doAttackHitByBow ->
        // reduceArrowCount.
        if (ps.Weapon == Fineage.Game.WeaponType.Bow)
        {
            var bow = player.Inventory?.GetEquipped(PaperdollSlot.RHand)?.Template;
            if (bow != null)
            {
                if (EnsureBowArrow(player, bow) == null)
                {
                    OutOfArrows(session);
                    return AttackOutcome.Refused();
                }

                // aCis Creature.doAttack: weaponItem.getMpConsume() after arrows + bow reuse, before doAttackHitByBow.
                if (!TryPayBowShotMp(session, player, bow))
                    return AttackOutcome.Refused();
            }
        }
        // Mobius doAttack (Creature.java:1122): the Attack packet and the damage rolls use the charge at swing
        // start (HITFLAG_USESS is set even on a miss). Discharge is decided after the rolls (see below).
        bool soulshot = player.SoulshotCharged;
        // Mobius doAttack turns the attacker to its target; the target's own facing decides back/side/front.
        player.Heading = ZoneCombat.HeadingFrom(player.X, player.Y, target.X, target.Y);
        // Mobius doAttackHitByDual: two independent rolls, each damage / 2. timeToHit is timeAtk/2, then the
        // hits are scheduled at sAtk/2 and sAtk, so timeAtk/4 and timeAtk/2. One Attack packet (the swing).
        // A bow hit lands at the full timeAtk (doAttackHitByBow HitTask delay sAtk = timeAtk), not timeAtk/2.
        bool dual = ps.Weapon is Fineage.Game.WeaponType.Dual or Fineage.Game.WeaponType.Fist;
        var (damage, flags) = RollPlayerMelee(player, ps, target, soulshot);
        int damage2 = 0;
        byte flags2 = 0;
        if (dual)
        {
            if ((flags & ZoneCombat.HitFlagMiss) == 0)
                damage /= 2;
            (damage2, flags2) = RollPlayerMelee(player, ps, target, soulshot);
            if ((flags2 & ZoneCombat.HitFlagMiss) == 0)
                damage2 /= 2;
        }

        long now = NowUnixMs();
        long atk = PlayerAttackTimeMs(player.ObjectId);
        long timeAtk = ZoneCombat.AttackTimeMs(ps.PAtkSpdPrecise);
        long firstHitMs = ZoneCombat.FirstHitDelayMs(ps.Weapon, timeAtk);
        // Mobius doAttackHitByPole ORs splash hits into hitted before the discharge (Creature.java:1456-1517,
        // 1218-1226). Collect them first so a splash hit still spends the charge, a total miss does not.
        var splash = CollectPoleSplashHits(player, target, ps, soulshot, now + firstHitMs);

        var attack = new AttackMsg
        {
            AttackerObjectId = player.ObjectId,
            AttackerWireGeneration = RequireWireGeneration(player),
            TargetObjectId = targetId,
            TargetWireGeneration = RequireWireGeneration(target),
            Damage = damage,
            Flags = flags,
            AttackerX = player.X,
            AttackerY = player.Y,
            AttackerZ = player.Z,
            TargetX = target.X,
            TargetY = target.Y,
            TargetZ = target.Z,
            SecondHit = dual ? (damage2, flags2) : null,
            SplashHits = AttackSplashWireSnapshot.FromPendingHits(splash, targetId)
        };

        // Swing now; HP drops at hitTime (Mobius onHitTimer). The attacker's damage lines go out with the hit
        // (Mobius onHitTimer -> sendDamageMessage), not here: sent at swing start they ran half a swing ahead of
        // the HP bar and the hit animation.
        bool landed = ZoneCombat.HitLanded(flags)
            || (dual && ZoneCombat.HitLanded(flags2))
            || splash.Exists(h => ZoneCombat.HitLanded(h.Flags));
        // [agent 1] Creature.java:1218-1226: discharge only when at least one hit of this swing landed.
        // A total miss keeps the charge; onHitTimer still calls rechargeShots, which is a no-op if still charged.
        if (ZoneCombat.ShouldDischargeSoulshot(soulshot, landed))
            player.SoulshotCharged = false;
        ReadOnlySpan<SwingHit> hits = dual
            ? [new SwingHit(damage, flags, firstHitMs, RechargeShots: true, AttackerLine: true),
               new SwingHit(damage2, flags2, timeAtk / 2, AttackerLine: true)]
            : [new SwingHit(damage, flags, firstHitMs, RechargeShots: true, AttackerLine: true)];
        StartSwing(player, target, attack, atk, now, "player", hits,
            ("weapon", ps.Weapon.ToString()), ("pAtkSpd", ps.PAtkSpd),
            ("atkCountMax", PlayerAtkCountMax(player)),
            ("splashExtra", Math.Max(0, PlayerAtkCountMax(player) - 1)),
            ("dmg2", dual ? damage2 : -1), ("flags2", flags2), ("hitDue2", dual ? now + timeAtk / 2 : -1),
            // [agent 1] The distance the swing was accepted at against the reach that allowed it (weapon attackRange +
            // both collision radii), in uu (52.5 uu = 1 m). A weapon whose data range is not what the player expects
            // shows up here as dist > reach-of-a-normal-weapon instead of as a feeling.
            ("weaponRange", ps.AttackRange), ("reach", PlayerReach(player, target)),
            ("dist", (int)Math.Round(Math.Sqrt(Math.Pow(player.X - target.X, 2) + Math.Pow(player.Y - target.Y, 2)))));
        if (ps.Weapon == Fineage.Game.WeaponType.Bow)
            ConsumeBowArrow(player);
        RefreshSharedOwnerCombatStance(player, now);
        foreach (var hit in splash)
            QueueMeleeHit(hit);

        return AttackOutcome.Swung(player.Attack.SwingEndUnixMs);
    }

}
