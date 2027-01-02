using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Drops;
using Fineage.Zone.Party;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    void ResolveMeleeHit(PendingMeleeHit hit, long now)
    {
        if (!_byId.TryGetValue(hit.AttackerId, out var attacker) || attacker.CurHp <= 0 || attacker.Dead)
        {
            TraceHitDropped(hit, now, "attacker-gone-or-dead");
            return;
        }
        // Mobius onHitTimer: recharge auto shots at hit time — also when the target died or left reach meanwhile.
        if (hit.RechargeShots && attacker.Kind == ZoneEntityKind.Player)
            RechargeAutoShots(attacker);
        else if (hit.RechargeShots && attacker.Summon != null && OwnerOf(attacker) is { } beastOwner)
            RechargeBeastShots(beastOwner, physical: true, magic: false);
        else if (hit.RechargeShots && attacker.Kind == ZoneEntityKind.Npc && attacker.Summon == null)
            NpcRechargeShots(attacker, physical: true, magic: false);
        if (!_byId.TryGetValue(hit.TargetId, out var target) || target.CurHp <= 0 || target.Dead)
        {
            TraceHitDropped(hit, now, "target-gone-or-dead");
            return;
        }
        // Mobius onHitTimer has no reach gate: the swing started in range and lands even if either side has run
        // off since (only !isInSurroundingRegion aborts). Dropping it on reach is what made the client show a hit
        // the server never applied (playtest 2026-11-28: 27 dmg shown, mob HP unchanged, dist 78 > reach 59).
        if (attacker.InstanceId != target.InstanceId ||
            !ZoneCombat.Within(attacker.X, attacker.Y, target.X, target.Y, ZoneCombat.SurroundingRegionRange))
        {
            TraceHitDropped(hit, now, "target-left-region",
                ("dist", (int)Math.Sqrt(Math.Pow(attacker.X - (double)target.X, 2) + Math.Pow(attacker.Y - (double)target.Y, 2))));
            return;
        }
        // Mobius onHitTimer -> sendDamageMessage: attacker lines at hit time on mobs/servitors use the rolled amount.
        if (hit.AttackerLine && target.Kind != ZoneEntityKind.Player)
            QueueAttackerDamageLine(attacker, target, hit.Damage, hit.Flags);
        if (CombatTrace.Enabled)
            CombatTrace.Write("combat.hit",
                ("t", now), ("atk", hit.AttackerId), ("tgt", hit.TargetId), ("dmg", hit.Damage), ("flags", hit.Flags),
                ("due", hit.DueUnixMs), ("lateMs", now - hit.DueUnixMs),
                ("sinceSwingMs", hit.SwingUnixMs > 0 ? now - hit.SwingUnixMs : -1),
                ("hpBefore", target.CurHp), ("line", hit.AttackerLine));

        // Mobius Creature.doAttack: any swing at a playable (hit or miss) runs updatePvPStatus on the players behind
        // both sides (a summon acts for its owner, a hit on a summon is a hit on its owner).
        var attackerPc = CreditOf(attacker);
        var targetPc = CreditOf(target);
        if (attackerPc.Kind == ZoneEntityKind.Player && targetPc.Kind == ZoneEntityKind.Player && !ReferenceEquals(attackerPc, targetPc))
            UpdatePvPStatus(attackerPc, targetPc, now);

        byte victimFlags = hit.Damage <= 0 ? (byte)(hit.Flags | ZoneCombat.HitFlagMiss) : hit.Flags;
        if (hit.Damage <= 0)
        {
            if (hit.AttackerLine)
            {
                if (target.Kind == ZoneEntityKind.Player)
                    QueueAttackerDamageLine(attacker, target, hit.Damage, hit.Flags);
            }
            SendVictimHitLines(attacker, target, hit.Damage, victimFlags);
            // Miss (Attack carried HitFlagMiss): no HP change / StatusUpdate. Mobius onHitTimer on a miss only sends
            // EVT_EVADED to the target AI (a no-op in CreatureAI/AttackableAI, Creature.java:4842-4848); EVT_ATTACKED,
            // reduceCurrentHp and so hate sit inside `if (!miss && damage > 0)` (Creature.java:4886, 4955-4959). So a
            // miss starts the attacker's stance (doAttack) and, against a player, that player's auto-attack stance
            // (onHitTimer clientStartAutoAttack), but never puts hate on an NPC. An aggressive mob still aggros by range.
            RefreshCombatStanceActor(attacker, now);
            if (target.Summon != null && OwnerOf(target) is { } summonOwner)
                RefreshSharedOwnerCombatStance(summonOwner, now);
            else if (target.Summon == null)
                target.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
            return;
        }

        if (target.Summon != null)
        {
            DamageSummon(attacker, target, hit.Damage, now);
            return;
        }

        if (target.Kind == ZoneEntityKind.Npc)
        {
            DamageNpcBy(attacker, target, hit.Damage, now);
            return;
        }

        if (DuelBlocksHit(attacker, target))
            return;
        // Mobius Creature.isInvul: admin_invul / setInvul blocks HP loss (hits still start combat / hate above).
        if (BlocksIncomingPlayableHarm(target))
            return;
        // Mobius CreatureAI.checkTargetLostOrDead (FAKE_DEATH_DAMAGE_STAND=true): a melee hit on a playing-dead pawn
        // stands it up before the damage lands.
        if (target.FakeDeath)
            WakeUpFromFakeDeath(target, "damage");
        var outcome = ApplyTargetDamage(target, attacker, hit.Damage);
        if (hit.AttackerLine)
            QueueAttackerDamageLine(attacker, target, outcome.OwnerDamageAfterRedirects, hit.Flags);
        if (target.Kind == ZoneEntityKind.Player)
            FanoutPlayableHitMessages(attacker, target, outcome, hit.Flags);
        ApplyReflectAndAbsorb(attacker, target, hit.Damage);
        if (_olympiadArena.Contains(attacker.ObjectId))
            _olympiad.Board.NoteDamage(attacker.ObjectId, hit.Damage);

        target.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
        FanoutVitals(target, PlayerVitalsStatus(target));
        // Mobius onCreatureDamageReceived → TriggerSkillByDamage (Mirage 445 cancels the attacker's target).
        RunDamageTriggers(target, attacker, hit.Damage);
        if (target.CurHp > 0)
            MaybeBreakCast(target, hit.Damage);
        if (target.CurHp <= 0)
        {
            if (attacker.Summon == null)
            {
                attacker.HateList.Remove(target.ObjectId);
                SetAggroTarget(attacker, MostHated(attacker));
            }
            else
            {
                attacker.Summon.TargetId = 0;
            }
            ApplyPlayerDeath(target, attacker.ObjectId);
        }
    }

    /// <summary>
    /// Damage on an NPC from a player or a summon (melee or skill). A summon's damage, quest attack and kill count for
    /// its owner (Mobius <c>asPlayer()</c>), while the monster hates the summon itself.
    /// </summary>
    void DamageNpcBy(ZoneEntity attacker, ZoneEntity target, int damage, long now)
    {
        // Mobius Creature.reduceCurrentHp: once _isDead is set, later hits in the same tick (queued melee,
        // cubic/signet/skill messages at the stage barrier) are not applied to the corpse at all.
        if (target.Dead)
            return;
        var credit = CreditOf(attacker);
        DuelNoteOutsideHit(attacker, target);
        // Castle gates / walls, towers and headquarters have their own Mobius reduceHp rules.
        if (SiegeNpcHit(credit, target, damage, now))
            return;
        // Mobius FolkStatus.reduceHp: swing may land, but Folk/Merchant/Trainer take no damage and never hate.
        if (!ZoneCombat.TakesNpcCombatDamage(target.NpcType, target.Attackable))
        {
            RefreshCombatStanceActor(attacker, now);
            return;
        }

        if (TryChestsAiOnAttack(attacker, target, damage, now))
            return;

        NotifyAcisMinionAssistOnNpcDamaged(target, attacker);

        TrySetOverhitValues(target, attacker, damage);
        ApplyTargetDamage(target, attacker, damage);
        ApplyReflectAndAbsorb(attacker, target, damage);
        FanoutVitals(target, StatusFor(target));
        RecordDamage(target, credit, damage);
        NoteHighestAttackerLevelForDrops(target, attacker);
        TryApplyRaidCurse(target, attacker, magicSkill: false, now);
        ApplyQuestAttack(credit, target, byPet: attacker.Summon?.Pet != null);
        bool skipHate = TryAttackableAiScriptOnNpcDamaged(target, attacker, credit, now);
        if (!skipHate && _byId.ContainsKey(target.ObjectId))
        {
            AddHate(target, attacker, DamageHate(damage, target.Level));
            NotifyFactionAssist(target, attacker, now);
        }
        if (IsGuard(target))
            CallGuardHelp(target, attacker);
        RefreshCombatStanceActor(attacker, now);
        if (_byId.ContainsKey(target.ObjectId) && target.CurHp <= 0)
        {
            if (attacker.Summon != null)
                attacker.Summon.TargetId = 0;
            var partyCatalog = _party.MembershipCatalog;
            if (RemoveDeadNpc(target, killer: credit, partyCatalog))
            {
                TryGrantFestivalBloodOffering(credit, target);
                GrantKillReward(credit, target, partyCatalog);
            }
        }
    }

    /// <summary>
    /// Mobius <c>Creature.doDie</c>: "killing is only possible one time" — the synchronized guard sets the dead flag
    /// before rewards, drops or decay, so a second damage source in the same tick cannot roll loot or pay XP again.
    /// A respawn materializes a fresh entity, so the flag does not leak into the next lifecycle.
    /// </summary>
    /// <returns><c>true</c> when this call performed the death transition; <c>false</c> when the NPC was already dead.</returns>
    bool RemoveDeadNpc(ZoneEntity npc, ZoneEntity? killer = null, PartyMembershipCatalog? partyCatalog = null)
    {
        if (npc.Dead)
            return false;
        TrySailrenOnNpcDeath(npc, killer);
        TryFourSepulchersOnNpcDeath(npc, killer);
        TryFeedableBeastsOnNpcRemoved(npc);
        TryPolymorphingAngelOnDeath(npc, killer);
        npc.Dead = true;
        npc.CurHp = 0;
        RiftOnBossNpcDeath(npc);
        TrySplendorOnDeath(npc);
        // Kill quest steps are not applied here. IQuestKillHook is the later combat entry.
        if (npc.SiegeNpc != null)
            OnSiegeNpcDied(npc);
        NoteBossDeath(npc);
        NoteRaidBossPoints(npc, killer);
        int objectId = npc.ObjectId;
        uint dieGeneration = RequireWireGeneration(npc);
        int npcId = npc.NpcId;
        int x = npc.X;
        int y = npc.Y;
        int z = npc.Z;

        var watchers = WatchingPlayers(objectId);

        // Mobius Creature.doDie -> stopAllEffects(): a corpse carries no debuffs. Clearing them before the Die packet
        // also empties the watchers' abnormal bar, so the client's stun/sleep pose no longer holds the pawn on the
        // Idle state and the death animation actually plays (Zariche/herbs included).
        if (npc.Abnormals.Count > 0)
        {
            npc.Abnormals.Clear();
            _byId.Leave(npc, ActiveSets.WithAbnormals);
            FanoutAbnormal(npc);
        }

        // Mobius Creature.doDie -> broadcastPacket(new Die(this)): client plays the death animation.
        CancelReturnHome(npc);
        SetAggroTarget(npc, 0);
        npc.Chasing = false;
        // Mobius Attackable.getMostHated returns null for a dead owner (isAlikeDead), and the list itself is dropped by
        // Creature.decayMe (Creature.java:2465) and rebuilt empty by Attackable.onSpawn (Attackable.java:1455). Ending the
        // fight at the death transition is the same observable state, and it means a corpse can never carry hate into
        // decay or respawn (no ghost aggro). DamageBy stays: Mobius Attackable.calculateRewards runs inside doDie over
        // the AggroInfo damage shares, and Fineage pays the kill after the transition.
        npc.HateList.Clear();
        List<int>? netWatchers = null;
        foreach (var watcher in watchers)
        {
            if (watcher.Session == null)
                continue;
            netWatchers ??= [];
            netWatchers.Add(watcher.ObjectId);
            if (watcher.Session.SelectedTargetId == objectId)
                watcher.Intent.AutoAttackTargetId = 0;
        }

        if (netWatchers is { Count: > 0 } && NetBridge != null)
        {
            NetBridge.FanoutDie(netWatchers, objectId, dieGeneration, killer?.ObjectId ?? 0);
        }

        npc.SweepItems.Clear();
        bool raid = npc.NpcType is "RaidBoss" or "GrandBoss";
        int dropAttackerLevel = npc.HighestAttackerLevel > 0
            ? npc.HighestAttackerLevel
            : killer?.Level ?? npc.Level;
        if (npc.SpoilerObjectId != 0 && _dropCatalog.TryGet(npcId, out var definition))
        {
            foreach (var stack in DropRoller.RollSpoil(definition, Rng(_dropRandom, npc), _dropRates, npc.Level, dropAttackerLevel, raid))
                npc.SweepItems.Add(stack);
        }

        int dropNpcId = ChestDropNpcId(npcId, npc.ChestSpecialDrop);
        PartyMembershipCatalog catalog = partyCatalog ?? _party.MembershipCatalog;
        int lootOwner = raid
            ? RaidLootOwnerObjectId(npc, killer, id => _byId.TryGetValue(id, out var e) ? e : null, catalog, CollisionRadiusOf)
            : killer?.ObjectId ?? 0;
        SpawnDeathDrops(dropNpcId, x, y, z, killer, watchers, npc.Level, dropAttackerLevel, raid, seeded: npc.Seeded,
            lootOwnerObjectId: lootOwner);
        CheckCursedDropOnMobDeath(npc, killer, Rng(_dropRandom, npc), watchers);
        // Mobius DecayTaskManager: a seeded corpse gets the same extension as a spoiled one (time to harvest).
        bool spoiled = npc.SpoilerObjectId != 0 || npc.Seeded;
        npc.CorpseAwaitingSweep = npc.SweepItems.Count > 0;
        if (spoiled)
            ZoneLog.Info($"corpse object={objectId} spoiler={npc.SpoilerObjectId} sweep={npc.SweepItems.Count}");
        // Mobius DecayTaskManager: DefaultCorpseTime, + SpoiledCorpseExtendTime when spoiled; unswept spoil decays with the corpse.
        SetDecayAtMs(npc, NowUnixMs() + _spoilRules.CorpseMs(spoiled));
        if (npc.NpcType is "RaidBoss" or "GrandBoss")
        {
            foreach (int minionId in npc.MinionIds.ToArray())
            {
                if (_byId.TryGetValue(minionId, out var minion))
                    DespawnNpc(minion);
            }
        }

        return true;
    }

    static void TraceHitDropped(PendingMeleeHit hit, long now, string reason, params (string Key, object? Value)[] extra)
    {
        if (!CombatTrace.Enabled)
            return;
        var fields = new List<(string Key, object? Value)>
        {
            ("t", now), ("atk", hit.AttackerId), ("tgt", hit.TargetId), ("dmg", hit.Damage), ("flags", hit.Flags),
            ("due", hit.DueUnixMs), ("lateMs", now - hit.DueUnixMs), ("reason", reason)
        };
        fields.AddRange(extra);
        CombatTrace.Write("combat.hit.dropped", fields.ToArray());
    }

    void DespawnNpc(ZoneEntity npc)
    {
        TryFeedableBeastsOnNpcRemoved(npc);
        int objectId = npc.ObjectId;
        uint despawnGeneration = RequireWireGeneration(npc);
        _signets.Remove(objectId);

        if ((npc.ActiveSets & ActiveSets.Thinking) != 0)
            DequeueThink(npc);

        _aoi.Leave(objectId);
        if (npc.Attackable && npc.Kind == ZoneEntityKind.Npc)
            RecordAntiBotMobDespawned(objectId);
        NoteNpcDespawned();
        npc.DropNetWatcherAudience();
        _byId.Remove(objectId);
        npc.SpoilerObjectId = 0;
        npc.ClearSeed();
        npc.SweepItems.Clear();
        npc.CorpseAwaitingSweep = false;
        SetDecayAtMs(npc, 0);
        npc.Chasing = false;
        SetAggroTarget(npc, 0);
        npc.LastAiTickMs = 0;
        ScheduleRespawn(objectId);

        // Every player, not only watchers: corpse despawn must clear selection and combat intents that still name this id.
        List<int>? netWatchers = null;
        BeginTargetLossBatch();
        try
        {
            foreach (var player in Players())
            {
                if (player.Session == null)
                    continue;
                if (player.Knownlist.Remove(objectId))
                {
                    UntrackWatcher(player.ObjectId, objectId);
                    netWatchers ??= [];
                    netWatchers.Add(player.ObjectId);
                }
                if (player.Session.SelectedTargetId == objectId
                    || player.Intent.AutoAttackTargetId == objectId
                    || player.Intent.ApproachTargetId == objectId
                    || player.Intent.PendingCastTargetId == objectId)
                    QueueKnownlistTargetLoss(player, objectId);
            }

            FlushTargetLossBatch();
        }
        finally
        {
            EndTargetLossBatch();
        }

        if (netWatchers is { Count: > 0 } && NetBridge != null)
            NetBridge.FanoutEntityDespawn(netWatchers, objectId, despawnGeneration);
    }

    internal void ApplyNpcDamageOnStep(ZoneEntity attacker, ZoneEntity target, int damage)
    {
        using (_affinity.Step())
            DamageNpcBy(attacker, target, damage, NowUnixMs());
    }

    bool VisibleTo(int observerId, int otherId)
    {
        if (!SameInstance(observerId, otherId))
            return false;
        // AOI never lists the observer on itself; callers that allow self-target gate earlier when they must.
        if (observerId == otherId)
            return true;
        if (!_byId.TryGetValue(observerId, out var observer))
            return false;
        // Players see through the knownlist (Mobius watch/forget hysteresis), not the tighter enter radius.
        // Combat reach and skill cast range stay in their own gates — a wider forget band must not extend them.
        // First-contact knownlist linking (spawn fanout, RefreshNpcWatchers) uses _aoi.CanSee directly, not here.
        if (observer.Kind == ZoneEntityKind.Player)
            return observer.Knownlist.Contains(otherId);
        return _aoi.CanSee(observerId, otherId);
    }
}
