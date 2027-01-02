using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius-style hit timing and mob retaliation.
/// Mobius: Creature.onMagicHitTimer applies skill damage at hitTime;
/// Attackable.addDamageHate + AttackableAI sets intention ATTACK on the attacker, the mob swings at Pspd until target dies or leaves.
/// </summary>
public sealed partial class ZoneWorld
{
    internal Task RunCombatTickAsync(CancellationToken ct)
    {
        RunStep(now =>
        {
            TickPlayerMovement(now);
            TickNpcMovement(now);
            RunNpcThinkTick(now);
            _simulationTicks.RunNow(_pendingHitStage, now);
            DrainCombatTimers(new TickContext(_simulationTicks.Tick, now, now));
            _simulationTicks.RunNow(_aggressionStage, now);
            TickLeash(now);
            _simulationTicks.RunNow(_mobAttackStage, now);
            TickSummons(now);
            TickCubics(now);
            TickDuels(now);
            TickCorpseDecay(now);
            TickQuestSpawns(now);
            TickSignets(now);
            TickSkillChannels(now);
            TickAttackStance(now);
        });

        return Task.CompletedTask;
    }

    void CollectPendingHits(TickContext tick, RegionWorkCollector work) => _byId.Collect(ActiveSets.PendingHit, work);

    void PendingHitEntity(int id, long now)
    {
        if (!_byId.TryGetValue(id, out var entity))
            return;
        if (entity.PendingHit == null)
        {
            _byId.Leave(entity, ActiveSets.PendingHit);
            return;
        }
        if (entity.PendingHit.DueUnixMs > now)
            return;
        if (entity.Kind == ZoneEntityKind.Player)
            ResolvePendingHit(entity, now);
        else if (entity.Kind == ZoneEntityKind.Npc)
            ResolveNpcPendingHit(entity, now);
    }

    void ResolvePendingHit(ZoneEntity player, long now)
    {
        var hit = player.PendingHit;
        SetPendingHit(player, null);
        if (hit == null || player.Dead)
            return;
        if (hit.Apply is DeferredEffect)
        {
            ResolveDeferredEffect(player, hit, now);
            return;
        }
        if (hit.Combat != null && _game.Skills.Find(hit.Combat.SkillId) is { } areaTemplate &&
            IsMultiHostileTarget(areaTemplate))
        {
            ResolveHostileAreaSkillDamage(player, hit, areaTemplate, now);
            return;
        }
        if (!_byId.TryGetValue(hit.TargetId, out var target) || target.CurHp <= 0 ||
            target.Kind is not (ZoneEntityKind.Npc or ZoneEntityKind.Player))
        {
            AbortCast(player, "target-gone", notify: false);
            return;
        }

        // Mobius onMagicLaunchedTimer: target escaped (effectRange) or out of sight at launch → abortCast, mpConsume not spent.
        if (hit.Combat != null)
        {
            int escape = Fineage.Game.Combat.CastRules.EscapeRange(hit.Combat.CastRange, hit.Combat.EffectRange);
            if (escape > 0 && !ZoneCombat.Within(player.X, player.Y, target.X, target.Y, SkillCastReach(escape, player, target)))
            {
                AbortCast(player, "escaped", notify: false);
                return;
            }

            if (!CanSeeTarget(player, target))
            {
                AbortCast(player, "no-los", notify: false);
                return;
            }
        }

        if (hit.Combat != null)
        {
            var launchTemplate = _game.Skills.Find(hit.Combat.SkillId) ?? _game.Skills.Require(hit.Combat.SkillId);
            if (!launchTemplate.TryLevelData(hit.Level, out var launchLevel))
                throw Fineage.Game.RequiredData.Required.Missing(
                    Fineage.Game.RequiredData.RequiredDataKind.Skill, hit.Combat.SkillId,
                    $"combat skill {hit.Combat.SkillId} missing lv{hit.Level}");
            if (hit.ChargeLaunchMp &&
                !TryPaySkillLaunchMpAtHit(player, launchTemplate, launchLevel))
                return;
        }

        // Mobius onMagicHitTimer pays mpConsume and then hpConsume before callSkill: the caster's own HP price lands
        // with the hit (and is flagged as a cost, so the client shows no hurt reaction). An aborted cast pays nothing.
        PayCastHpAtHit(player, hit);

        // Mobius rolls in onMagicHitTimer, at the same hitTime as onMagicLaunchedTimer: the roll is taken first so the
        // MagicSkillLaunched broadcast to the caster's knownlist carries the target row the client presents.
        var share = hit.Combat != null ? new SkillCastResourceShare { MpPaid = true } : null;
        var roll = hit.Combat != null
            ? RollSkillDamage(player, target, hit.Combat, hit.Level, share: share)
            : new SkillHitRoll(hit.Damage, 0);
        int damage = roll.Damage;
        var combatTemplate = hit.Combat != null
            ? (_game.Skills.Find(hit.Combat.SkillId) ?? _game.Skills.Require(hit.Combat.SkillId))
            : null;
        if (combatTemplate != null && target.Kind == ZoneEntityKind.Player)
            FlagHostileSkillPvP(player, target, now);
        var reflect = combatTemplate != null
            ? RollAcisSkillReflect(target, combatTemplate, player)
            : ZoneCombat.AcisSkillReflect.Failed;
        var (reportedDamage, magicRedirect, physicalVengeance) = combatTemplate != null
            ? ResolveSkillReflectDamage(player, target, combatTemplate, damage, reflect)
            : (damage, false, 0);
        int launchedDamage = magicRedirect ? 0 : damage;
        damage = reportedDamage;
        if (share != null && share.ShotsCaptured)
            DischargeCastShots(player, share.Soulshot, share.Spiritshot, combatTemplate);
        if (hit.Combat != null)
        {
            FanoutSkillHitLaunched(player, hit.Combat.SkillId, hit.Level, target, launchedDamage, roll.Flags);
            ApplyFocusEnergyAfterCombatHit(player, hit.Combat.SkillId, hit.Level);
            ZoneHotPathLogs.MobSkillHit(hit.Combat.SkillId, hit.Level, target.ObjectId, damage);
            // Mobius onMagicHitTimer → sendDamageMessage for mobs: same moment as hostile area skills (see
            // ResolveHostileAreaSkillDamage). Playable victims get the line in ApplySkillDamageToPlayer at the barrier.
            if (damage > 0 && target.Kind != ZoneEntityKind.Player)
                QueueAttackerDamageLine(player, target, damage, roll.Flags);
        }

        // The target may be owned by another region: HP, hate, death and rewards travel as region messages and land
        // at the stage barrier (outside a body, Post applies them at once).
        Post(new SkillDamageMessage(player.ObjectId, target.ObjectId, damage, hit.Combat?.SkillId ?? 0, hit.Level, now,
            roll.Lethal, roll.Flags, 0, roll.AcisShieldDefense, reflect, magicRedirect, physicalVengeance));

        // Debuff-nukes (Aura Flare, Fire Vortex, …): the abnormal lands with the damage at hitTime. Mobius applies
        // it to a playable only when the hit dealt damage; a monster takes it either way.
        if (hit.Combat != null && target.Summon == null && (damage > 0 || target.Kind == ZoneEntityKind.Npc) &&
            _game.Skills.Find(hit.Combat.SkillId) is { AppliesAbnormal: true } nuke &&
            nuke.TryLevelData(hit.Level, out _))
        {
            Post(new AbnormalApplyMessage(player.ObjectId, target.ObjectId, hit.Combat.SkillId, hit.Level, now,
                share?.Spiritshot ?? 0, roll.AcisShieldDefense, reflect));
        }
    }

    /// <summary>
    /// The target side of a player's skill hit (Mobius <c>onMagicHitTimer</c>): HP, hate, drain, death and rewards.
    /// Runs where the target may be written: at the stage barrier (<see cref="SkillDamageMessage"/>) or anywhere a
    /// region body is not running.
    /// </summary>
    void ApplyPlayerSkillDamage(ZoneEntity player, ZoneEntity target, int damage, int skillId, int level, long now, byte flags = 0)
    {
        // Two pending hits due in the same tick both reach the barrier before either is applied; the first one's
        // death flag makes the second a no-op instead of a second death/drop/reward roll.
        if (target.Dead)
            return;
        if (target.Summon != null)
        {
            UpdatePvPStatus(player, CreditOf(target), now);
            if (skillId > 0 && damage > 0)
                ApplyAcisDrainHeal(player, target, damage, skillId, level);
            DamageSummon(player, target, damage, now);
            return;
        }
        if (target.Kind == ZoneEntityKind.Player)
        {
            if (skillId > 0 && damage > 0)
                ApplyAcisDrainHeal(player, target, damage, skillId, level);
            ApplySkillDamageToPlayer(player, target, damage, now, flags);
            return;
        }
        if (SiegeNpcHit(player, target, damage, now))
            return;
        // Mobius FolkStatus: offensive skills may cast on merchants, but they take no HP / hate.
        if (!ZoneCombat.TakesNpcCombatDamage(target.NpcType, target.Attackable))
        {
            RefreshSharedOwnerCombatStance(player, now);
            return;
        }
        if (TryChestsAiOnAttack(player, target, damage, now))
            return;
        DuelNoteOutsideHit(player, target);
        bool magicSkill = (skillId > 0 && _skillCombat.TryGet(skillId, out var combatData) && combatData is { Kind: SkillDamageKind.Magical })
                          || (skillId > 0 && _game.Skills.Find(skillId) is { MagicType: 1 });
        if (TryApplyRaidCurse(target, player, magicSkill, now))
            return;

        TrySetOverhitValues(target, player, damage);
        if (skillId > 0 && damage > 0)
            ApplyAcisDrainHeal(player, target, damage, skillId, level);
        ApplyTargetDamage(target, player, damage);
        FanoutVitals(target, StatusFor(target));
        RecordDamage(target, player, damage);
        ApplyQuestAttack(player, target);
        bool skipHate = TryAttackableAiScriptOnNpcDamaged(target, player, player, now);
        if (!skipHate && _byId.ContainsKey(target.ObjectId))
        {
            AddHate(target, player, DamageHate(damage, target.Level));
            NotifyFactionAssist(target, player, now);
        }
        RefreshSharedOwnerCombatStance(player, now);

        if (_byId.ContainsKey(target.ObjectId) && target.CurHp <= 0 && RemoveDeadNpc(target, killer: player))
            GrantKillReward(player, target);
    }

    /// <summary>Offensive skill landing on a player: CP/HP, purple name, cast break, death. Same gate as a melee hit.</summary>
    TargetDamageOutcome ApplySkillDamageToPlayer(ZoneEntity attacker, ZoneEntity target, int damage, long now, byte flags = 0)
    {
        // Mobius callSkill: an offensive skill on a playable flags the caster whether it landed for damage or not.
        if (attacker.Kind == ZoneEntityKind.Player)
            UpdatePvPStatus(attacker, target, now);
        if (damage <= 0)
        {
            attacker.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
            target.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
            return TargetDamageOutcome.None;
        }

        if (DuelBlocksHit(attacker, target))
            return TargetDamageOutcome.None;
        if (BlocksIncomingPlayableHarm(target))
            return TargetDamageOutcome.None;
        // Mobius CreatureAI.checkTargetLostOrDead with Config.FAKE_DEATH_DAMAGE_STAND=true (CT0 default): a hit on a
        // playing-dead pawn stands it up (stopFakeDeath(true)) instead of killing the corpse.
        if (target.FakeDeath)
            WakeUpFromFakeDeath(target, "damage");
        var dealt = ApplyTargetDamage(target, attacker, damage);
        ApplyReflectAndAbsorb(attacker, target, damage);
        target.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
        FanoutVitals(target, PlayerVitalsStatus(target));
        if (attacker.Kind == ZoneEntityKind.Player && damage > 0)
            QueueAttackerDamageLine(attacker, target, dealt.OwnerDamageAfterRedirects, flags);
        FanoutPlayableHitMessages(attacker, target, dealt, flags);
        // Mobius onCreatureDamageReceived → TriggerSkillByDamage (Mirage 445).
        RunDamageTriggers(target, attacker, damage);
        if (target.CurHp > 0)
        {
            MaybeBreakCast(target, damage);
            return dealt;
        }

        ApplyPlayerDeath(target, attacker.ObjectId);
        return dealt;
    }

    void CollectAiBusy(TickContext tick, RegionWorkCollector work) => _byId.Collect(ActiveSets.AiBusy, work);

    void MobAttackEntity(int id, long now)
    {
        if (!_byId.TryGetValue(id, out var npc) || npc.Kind != ZoneEntityKind.Npc || npc.AggroTargetId <= 0 || npc.Summon != null ||
            IsTreasureBox(npc.NpcId))
            return;
        if (npc.CurHp <= 0)
        {
            SetAggroTarget(npc, 0);
            npc.HateList.Clear();
            StopTimedMove(npc);
            return;
        }
        // aCis thinkAttack: attack timeout → stopHating(current), targetReconsider, else ACTIVE + walk (no teleport).
        if (npc.AttackTimeoutAtMs > 0 && now >= npc.AttackTimeoutAtMs)
        {
            int timedOut = npc.AggroTargetId;
            if (timedOut > 0)
                StopHating(npc, timedOut);
            int next = MostHated(npc);
            npc.AttackTimeoutAtMs = 0;
            if (next > 0)
            {
                SetAggroTarget(npc, next);
                npc.AttackTimeoutAtMs = now + AttackTimeoutMs;
                npc.NextMobAttackMs = now + ZoneCombat.HitTimeMs(NpcPAtkSpd(npc));
                return;
            }

            GoActiveAfterFight(npc, now);
            return;
        }
        if (!_byId.TryGetValue(npc.AggroTargetId, out var player) ||
            !IsValidMobAttackTarget(npc, player) ||
            !SameInstance(npc.ObjectId, player.ObjectId) ||
            !ZoneCombat.WithinAggroForgetRange(npc.X, npc.Y, player.X, player.Y))
        {
            // Mobius AggroList: drop the gone target, fall to the next most hated; none left -> disengage.
            // AggroInfo.checkHate / thinkActive decide *what* disengaging means (walk home only past
            // MaxDriftRange, otherwise plain ACTIVE), so that decision lives in GoActiveAfterFight.
            npc.HateList.Remove(npc.AggroTargetId);
            int next = MostHated(npc);
            if (next > 0)
            {
                SetAggroTarget(npc, next);
                npc.NextMobAttackMs = now + ZoneCombat.HitTimeMs(NpcPAtkSpd(npc));
                return;
            }
            GoActiveAfterFight(npc, now);
            return;
        }
        int topHate = MostHated(npc);
        if (topHate > 0)
            SetAggroTarget(npc, topHate);
        bool summonTarget = player.Summon != null;
        if (!summonTarget)
            NotifyFactionAssist(npc, player, now, thinkAttackThrottle: true);
        npc.LastAiTickMs = now;
        // Mobius onEvtAfraid: the first step is away from the caster; later steps follow heading.
        if (IsFeared(npc))
        {
            if (now >= npc.FearFleeAtUnixMs)
                StartFearFlee(npc, from: null, alongHeading: true);
            return;
        }
        // CC immobilize: no chase and no swing. ImmobileBuff: no chase, but adjacent melee still runs (Mobius).
        if (MobAttackThinkStoppedByImmobilize(npc, player))
            return;

        double meleeDist = PlanarDistance(npc, player);
        // aCis CAST CHECK (short/long damage skills) before the melee-range gate.
        if (!summonTarget && MobThinkAttackCastPhase(npc, player, meleeDist, now))
            return;

        // aCis 382 AttackableAI.thinkAttack melee gate: dynamic range, then LOS; chase uses live pawn offset / pathfind.
        var think = MobMeleeThinkRangeFor(npc, player);
        bool inMeleeReach = meleeDist <= think.Range;
        bool los = CanSeeTarget(npc, player);
        if (!inMeleeReach)
        {
            MobDirectChaseStep(npc, player, think.ChaseOffset, now);
            return;
        }

        if (!los)
        {
            MobLosChaseStep(npc, player, now);
            return;
        }
        if (npc.Chasing)
        {
            npc.Chasing = false;
            // Arrived: halt at the server position; Mobius sends a final MoveToLocation/StopMove at the reached spot.
            StopTimedMove(npc);
            BroadcastNpcMove(npc, npc.X, npc.Y, npc.Z);
        }
        // aCis FLEE CHECK runs before the melee swing, not behind NextMobAttackMs.
        if (npc.CastingUntilMs <= now && MobTryAcisMeleeFlee(npc, player, meleeDist, now))
            return;
        // NextMobAttackMs: think delays (first strike, target switch, skill reuse); the swing in flight is the attack
        // state (Mobius isAttackingNow), whose ready-to-act timer brings the mob back here at its end.
        if (now < npc.NextMobAttackMs || npc.CastingUntilMs > now || !CanStartSwing(npc, now))
            return;
        // Mobius thinkAttack: SUICIDE (HP&lt;30%), then HEAL/BUFF/control/debuff, then ATTACK skill chance.
        // Against a summon only the melee swing is used here (NPC skill paths roll against a player).
        if (summonTarget)
        {
            NpcMeleeSwing(npc, player, now);
            return;
        }
        if (TryNpcSuicideSkill(npc, player, now))
            return;
        if (TryNpcHealSkill(npc, now))
            return;
        if (TryNpcSelfBuffSkill(npc, now))
            return;
        if (TryNpcImmobilizeSkill(npc, player, now))
            return;
        if (TryNpcSilenceSkill(npc, player, now))
            return;
        if (TryNpcDebuffSkill(npc, player, now))
            return;
        NpcMeleeSwing(npc, player, now);
    }

    /// <summary>
    /// Mobius <c>Npc.doAttack</c> (monster or summon victim alike): one swing of <c>500000/pAtkSpd</c> ms whose hit
    /// lands at half of it, through the shared attack pipeline.
    /// </summary>
    void NpcMeleeSwing(ZoneEntity npc, ZoneEntity victim, long now)
    {
        if (victim.Kind == ZoneEntityKind.Player)
            TryHotSpringsOnAttackAct(npc, victim, now);
        int pAtkSpd = NpcPAtkSpd(npc);
        int atkMs = ZoneCombat.AttackTimeMs(pAtkSpd);
        var (damage, flags) = NpcMeleeRoll(npc, victim);
        // The victim may be owned by another region: the combat-stance write lands at the stage barrier.
        AtBarrier(() => victim.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis);
        var attack = new AttackMsg
        {
            AttackerObjectId = npc.ObjectId,
            AttackerWireGeneration = RequireWireGeneration(npc),
            TargetObjectId = victim.ObjectId,
            TargetWireGeneration = RequireWireGeneration(victim),
            Damage = damage,
            Flags = flags,
            AttackerX = npc.X,
            AttackerY = npc.Y,
            AttackerZ = npc.Z,
            TargetX = victim.X,
            TargetY = victim.Y,
            TargetZ = victim.Z
        };
        // Swing now; the victim's HP drops at hitTime (Mobius onHitTimer).
        StartSwing(npc, victim, attack, atkMs, now, "npc", [new SwingHit(damage, flags, atkMs / 2, RechargeShots: true)],
            ("npcId", npc.NpcId), ("pAtkSpd", pAtkSpd));
    }
}
