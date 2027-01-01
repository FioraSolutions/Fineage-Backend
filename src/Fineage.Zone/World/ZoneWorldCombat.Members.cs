using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Drops;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    int NpcPAtkSpd(ZoneEntity npc) =>
        Math.Max(1, StatMods(npc).Apply(CombatStat.PAtkSpd, npc.PAtkSpd > 0 ? npc.PAtkSpd : ZoneCombat.DefaultNpcPAtkSpd));

    internal int NpcMAtkSpd(ZoneEntity npc) =>
        ZoneCombat.CapCastSpd(StatMods(npc).Apply(CombatStat.MAtkSpd,
            npc.MAtkSpd > 0 ? npc.MAtkSpd : ZoneCombat.MobiusBaseCastSpeed));

    (int Damage, byte Flags) NpcMeleeRoll(ZoneEntity npc, ZoneEntity player)
    {
        if (npc.PAtk <= 0)
            return (ZoneCombat.MobMeleeDamage(npc.Level), 0);
        double pDef, evasion, shieldRate;
        int shieldDef;
        if (player.Kind == ZoneEntityKind.Npc)
        {
            // NPC against NPC (summon ↔ monster): both sides from their templates.
            pDef = NpcPDef(player);
            evasion = NpcEvasion(player);
            shieldRate = ShieldRateInArc(player, npc, NpcShieldRate(player), 0);
            shieldDef = player.ShieldDef;
        }
        else
        {
            var ps = PlayerStats(player);
            pDef = ps.PDefPrecise;
            evasion = ps.Evasion;
            shieldRate = ShieldRateInArc(player, npc, ps.ShieldRate, ps.ShieldDefAngle);
            shieldDef = ps.ShieldDef;
        }
        npc.Heading = ZoneCombat.HeadingFrom(npc.X, npc.Y, player.X, player.Y);
        // Mobius doAttack: the swing carries the charge rechargeShots left on the NPC (Attack isChargedShot).
        bool ownedSummon = npc.Summon != null;
        bool ss = ownedSummon ? npc.SoulshotCharged : npc.NpcSoulshotCharged;
        var position = ZoneCombat.PositionOf(npc.X, npc.Y, player.X, player.Y, player.Heading);
        bool pvp = PlayableVsPlayableFor(npc, player);
        double pvpMul = ZoneCombat.PvpAttackerDamageMultiplier(
            PvpAttackerMods(npc), ZoneCombat.PvpDamageChannel.PhysicalAuto, pvp);
        var roll = ZoneCombat.RollMelee(Rng(_combatRandom, npc), StatMods(npc).Apply(CombatStat.PAtk, npc.PAtk), pDef, NpcAccuracy(npc), evasion,
            NpcCritPermille(npc), npc.RandomDamage, ss, 0, shieldRate, shieldDef, false,
            ZoneCombat.HitConditionBonus(npc.X, npc.Y, npc.Z, player.X, player.Y, player.Z, player.Heading, IsNight),
            StatMods(npc).Apply(CombatStat.CritDmg, 1d),
            weaponTraitBonus: 1d,
            critDamageAdd: 0,
            proximity: ZoneCombat.ProximityBonus(position),
            pvpAttackerMultiplier: pvpMul,
            TargetDefenceMods(player),
            NpcAttackerWeaponVulnStat(npc));
        // Mobius Creature.doAttack: "If we didn't miss the hit, discharge the soulshots" — a miss keeps the charge.
        if (ss && ZoneCombat.HitLanded(roll.Flags))
        {
            if (ownedSummon)
                npc.SoulshotCharged = false;
            else
                npc.NpcSoulshotCharged = false;
        }
        return roll;
    }

    /// <summary>
    /// Mobius <c>Npc.rechargeShots(physical, magic)</c>: per requested kind, roll <c>Rnd.get(100) &gt; chance</c>
    /// against the stock; a pass spends one shot, shows the glow (2154 / 2061) and sets the charge. A failed or
    /// empty soulshot roll returns before the spiritshot one, exactly like the Java early <c>return</c>.
    /// </summary>
    void NpcRechargeShots(ZoneEntity npc, bool physical, bool magic)
    {
        if (npc.NpcSoulShotLeft <= 0 && npc.NpcSpiritShotLeft <= 0)
            return;
        if (physical)
        {
            if (npc.NpcSoulShotLeft == 0 || Rng(_combatRandom, npc).Next(100) > npc.NpcSoulShotChance)
                return;
            npc.NpcSoulShotLeft--;
            FanoutNpcShotGlow(npc, soul: true);
            npc.NpcSoulshotCharged = true;
        }
        if (magic)
        {
            if (npc.NpcSpiritShotLeft == 0 || Rng(_combatRandom, npc).Next(100) > npc.NpcSpiritShotChance)
                return;
            npc.NpcSpiritShotLeft--;
            FanoutNpcShotGlow(npc, soul: false);
            npc.NpcSpiritshotCharged = true;
        }
    }

    internal void NpcMeleeSwingOnStep(ZoneEntity npc, ZoneEntity victim, long now) =>
        RunOnWorldThread(() => NpcMeleeSwing(npc, victim, now));

    internal void NpcRechargeShotsOnStep(ZoneEntity npc, bool physical, bool magic) =>
        RunOnWorldThread(() => NpcRechargeShots(npc, physical, magic));

    /// <summary>
    /// One combat cadence on demand (tests): the every-step stages the live loop runs, at the current tick, without
    /// advancing the clock, so slow stages keep their phase.
    /// </summary>
    internal async Task RunPlayerCombatTickAsync(CancellationToken ct)
    {
        RunStep(now => _simulationTicks.RunPeriod(1, now));
        _fanoutDispatcher.WaitUntilIdle();
        await Task.CompletedTask.ConfigureAwait(false);
    }

    /// <summary>Players swinging this tick, bucketed by owning region for the auto-attacks region stage.</summary>
    void CollectAutoAttackers(TickContext tick, RegionWorkCollector work)
    {
        foreach (var player in _inWorldPlayers)
        {
            if (player.Session != null && player.Intent.AutoAttackTargetId > 0)
                work.Add(_byId.OwnerOf(player).Region, player.ObjectId);
        }
    }

    void AutoAttackEntity(int objectId, long now)
    {
        if (_byId.TryGetValue(objectId, out var player) && player.Kind == ZoneEntityKind.Player)
            TickAutoAttack(player, now);
    }

    /// <summary>
    /// Mobius AI_INTENTION_ATTACK think: validate the intention, run to the target when out of reach, and swing
    /// through <see cref="TryAttack"/> once the previous swing has ended. Runs from the auto-attack region stage
    /// (<paramref name="settledByStage"/>: the movement stages already settled every mover at this tick) and from
    /// the ready-to-act timer at the swing end (world context, movers advanced here).
    /// </summary>
    void TickAutoAttack(ZoneEntity player, long now, bool settledByStage = true)
    {
        var session = player.Session;
        if (session == null || player.Intent.AutoAttackTargetId <= 0)
            return;
        // Mobius thinkAttack / notifyActionReadyToAct: an ATTACK intention waits out the cast — no moveToPawn,
        // no doAttack, until !isCastingNow().
        if (IsCasting(player, now))
            return;
        Advance(player);
        int targetId = player.Intent.AutoAttackTargetId;
        if (player.Dead || !_byId.TryGetValue(targetId, out var target) || target.CurHp <= 0 || session.SelectedTargetId != targetId)
        {
            AbortAttack(player, "target-lost");
            return;
        }
        if (target.InstanceId != player.InstanceId)
        {
            AbortAttack(player, "target-instance");
            return;
        }
        if (!VisibleTo(player.ObjectId, targetId))
        {
            AbortAttack(player, "target-not-visible");
            return;
        }
        if (target.MoveActive)
            Advance(target);
        if (player.Sitting || IsActionBlocked(player) || IsPhysicallyMuted(player) ||
            HostilePlayableRefused(session, player, target, badSkill: false) ||
            SiegeFriendRefused(session, player, target) ||
            PeacePlayableRefused(session, player, target, notify: false))
        {
            AbortAttack(player, "attack-blocked");
            return;
        }

        // Mid-run: repath if the target drifted, or if we stopped short of reach (geo wall / failed path).
        if (player.Intent.ApproachTargetId == targetId && now < player.Intent.ApproachArriveUnixMs)
        {
            bool targetMoved = !ZoneCombat.Within(target.X, target.Y, player.Intent.ApproachTargetX, player.Intent.ApproachTargetY,
                ZoneCombat.ApproachRepathDistance);
            // A pathfind already queued for this approach is not "stuck". Re-entering here
            // would ask for another search on every tick. A pawn that failed to close the distance also waits out its
            // backoff first: the target must actually move, or the wait expire, before the search is paid for again.
            bool stuckShort = !player.MoveActive && !player.PathfindPending
                && !ZoneCombat.Within(player.X, player.Y, target.X, target.Y, PlayerReach(player, target));
            if ((targetMoved || stuckShort) && ApproachRetryDue(player, target, now))
            {
                long re = ApproachTarget(player, target, PlayerReach(player, target));
                if (re < 0)
                {
                    AbortAttack(player, "approach-failed");
                    SendActionFailed(player);
                    return;
                }
                player.Intent.NextAutoAttackUnixMs = now + re;
            }
            return;
        }

        // Approach arrival / backoff re-check, then the swing in flight (Mobius isAttackingNow): the ready-to-act
        // timer comes back at its end.
        if (now < player.Intent.NextAutoAttackUnixMs || !CanStartSwing(player, now))
            return;
        if (!ZoneCombat.Within(player.X, player.Y, target.X, target.Y, PlayerReach(player, target)))
        {
            if (!ApproachRetryDue(player, target, now))
            {
                // Still backing off from a failed attempt at this target; re-check once the wait is over instead of
                // re-running the search every tick.
                player.Intent.NextAutoAttackUnixMs = now + ApproachRetryDelayMs(player.Intent.ApproachAttempts);
                return;
            }

            // Target moved away: Mobius re-issues moveToPawn and keeps the attack intention.
            long ms = ApproachTarget(player, target, PlayerReach(player, target));
            if (ms < 0)
            {
                AbortAttack(player, "approach-failed");
                SendActionFailed(player);
                return;
            }
            player.Intent.NextAutoAttackUnixMs = now + ms;
            return;
        }
        player.Intent.ClearApproach();
        // Mobius thinkAttack: Ctrl / forced is decided on the initial attack click only; the running ATTACK
        // intention keeps swinging until cleared. Re-run the white-player / own-summon gate only after a cast wait.
        bool revalidateForce = player.Intent.PendingForceRevalidate;
        var outcome = TryAttack(session, targetId, forced: player.Intent.AutoAttackForced,
            advanceMoves: !settledByStage, checkForceGate: revalidateForce);
        if (outcome.Kind == AttackOutcomeKind.Swung)
            player.Intent.PendingForceRevalidate = false;
        if (outcome.Kind == AttackOutcomeKind.Refused)
            AbortAttack(player, revalidateForce ? "force-revalidate-failed" : "swing-refused:" + outcome.Error);

        void Advance(ZoneEntity mover)
        {
            if (settledByStage)
                AdvanceMoveSettled(mover, now);
            else
                AdvanceMove(mover, now);
        }
    }

    static StatusUpdateMsg StatusFor(ZoneEntity entity) => new()
    {
        ObjectId = entity.ObjectId,
        WireGeneration = RequireWireGeneration(entity),
        AttributeIds = [InterludeStatus.CurHp, InterludeStatus.MaxHp],
        Values = [entity.CurHp, entity.MaxHp]
    };

    void QueueAttackerDamageLine(ZoneEntity attacker, ZoneEntity target, int damage, byte flags = 0)
    {
        // Mobius Player.sendDamageMessage: YOU_HAVE_MISSED / CRITICAL_HIT / YOU_HIT_FOR_S1_DAMAGE go to the attacker
        // only, never to watchers (they read the numbers from the Attack packet).
        if (attacker.Session == null || NetBridge == null)
            return;
        if ((flags & ZoneCombat.HitFlagMiss) != 0)
        {
            NetBridge.FanoutSystemMessage([attacker.ObjectId], Localize(attacker, CombatLines.Missed()));
            return;
        }
        if ((flags & ZoneCombat.HitFlagCrit) != 0)
            NetBridge.FanoutSystemMessage([attacker.ObjectId], Localize(attacker, CombatLines.CriticalHit()));
        if (damage <= 0)
            return;

        NetBridge.FanoutSystemMessage(
            [attacker.ObjectId],
            Localize(attacker, CombatLines.HitTarget(target.Name, damage)));
    }

    /// <summary>
    /// Mobius/aCis hit-time chat after redirects: victim sees owner damage after transfer pain; a playable attacker in PvP
    /// with transfer pain gets <c>GIVEN_S1_DAMAGE_TO_YOUR_TARGET_AND_S2_DAMAGE_TO_SERVITOR</c> (1130).
    /// </summary>
    void FanoutPlayableHitMessages(ZoneEntity attacker, ZoneEntity victim, TargetDamageOutcome outcome, byte flags = 0)
    {
        if (victim.Kind != ZoneEntityKind.Player || victim.Session == null)
            return;

        int ownerDamage = outcome.OwnerDamageAfterRedirects;
        SendVictimHitLines(attacker, victim, ownerDamage, flags);

        if (outcome.TransferPainToServitor <= 0 || ownerDamage <= 0 || NetBridge == null)
            return;
        if (!AttackerAbsorbsCp(attacker, victim))
            return;

        // aCis: 1130 is additive to the normal attacker damage line (QueueAttackerDamageLine), not a replacement.
        var attackerPc = CreditOf(attacker);
        if (attackerPc.Session == null)
            return;
        NetBridge.FanoutSystemMessage(
            [attackerPc.ObjectId],
            Localize(attackerPc, CombatLines.GivenTargetAndServitorDamage(ownerDamage, outcome.TransferPainToServitor)));
    }

    /// <summary>
    /// Victim side of a melee / skill hit (Mobius PlayerStatus.reduceHp S1_HIT_YOU_FOR_S2_DAMAGE,
    /// Creature.sendDamageMessage YOU_HAVE_AVOIDED_S1_S_ATTACK, Formulas.calcShldUse shield line). Victim only.
    /// </summary>
    void SendVictimHitLines(ZoneEntity attacker, ZoneEntity victim, int damage, byte flags)
    {
        if (victim.Kind != ZoneEntityKind.Player || victim.Session == null || NetBridge == null)
            return;
        if ((flags & ZoneCombat.HitFlagMiss) != 0)
        {
            NetBridge.FanoutSystemMessage([victim.ObjectId], Localize(victim, CombatLines.AvoidedAttack(attacker.Name)));
            return;
        }
        if ((flags & ZoneCombat.HitFlagShield) != 0)
            NetBridge.FanoutSystemMessage([victim.ObjectId], Localize(victim, CombatLines.ShieldDefense()));
        if (damage > 0)
            NetBridge.FanoutSystemMessage([victim.ObjectId], Localize(victim, CombatLines.HitYou(attacker.Name, damage)));
    }

    /// <summary>
    /// Mobius <c>Creature.broadcastPacket</c> audience for an actor's visual (Attack, MagicSkillUse, MagicSkillLaunched,
    /// MagicSkillCanceled): the actor itself plus every player whose knownlist holds the actor. A player target is
    /// always included (it is necessarily in the actor's AOI when the packet is legal).
    /// </summary>
    List<int>? ActorAudience(ZoneEntity actor, ZoneEntity? target = null) => ActorNetWatchers(actor, target);

    void FanoutAttack(ZoneEntity attacker, ZoneEntity target, AttackMsg attack)
    {
        if (ActorAudience(attacker, target) is { Count: > 0 } netWatchers && NetBridge != null)
            NetBridge.FanoutAttackState(netWatchers, attack);
    }

    /// <summary>Mobius MagicSkillLaunched broadcast at hitTime.</summary>
    void FanoutSkillLaunched(ZoneEntity caster, int skillId, int level, params ZoneEntity[] targets) =>
        FanoutSkillLaunched(caster, skillId, level, targets, []);

    /// <summary>MagicSkillLaunched of a damage skill: the target row (damage + hit flags) rides on the packet.</summary>
    void FanoutSkillHitLaunched(ZoneEntity caster, int skillId, int level, ZoneEntity target, int damage, byte flags) =>
        FanoutSkillLaunched(caster, skillId, level, [target], [new SkillHitRow(target.ObjectId, damage, flags)]);

    void FanoutSkillLaunched(ZoneEntity caster, int skillId, int level, ZoneEntity[] targets, SkillHitRow[] hits)
    {
        if (skillId <= 0 || NetBridge == null)
            return;
        if (ActorAudience(caster, targets.Length > 0 ? targets[0] : null) is { Count: > 0 } netWatchers)
            NetBridge.FanoutMagicSkillLaunched(netWatchers, caster.ObjectId, skillId, Math.Max(1, level),
                targets.Select(t => t.ObjectId).ToArray(), hits);
    }
}
