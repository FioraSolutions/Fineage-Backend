using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    void ApplyNpcSupportEffect(
        ZoneEntity caster,
        ZoneEntity target,
        NpcAiSupportSkill skill,
        NpcSupportKind kind,
        long now)
    {
        caster.CurMp = Math.Max(0, caster.CurMp - skill.Mp);
        switch (kind)
        {
            case NpcSupportKind.Heal:
                if (target.MaxHp <= 0 || skill.Amount <= 0)
                    return;
                int before = target.CurHp;
                target.CurHp = Math.Min(target.MaxHp, target.CurHp + skill.Amount);
                ZoneHotPathLogs.NpcSupportHeal(skill.SkillId, caster.NpcId, before, target.CurHp, skill.Amount);
                break;
            case NpcSupportKind.Buff:
            case NpcSupportKind.Debuff:
            case NpcSupportKind.Immobilize:
            case NpcSupportKind.Silence:
                if (skill.AbnormalTimeSeconds <= 0)
                    return;
                // Debuffs/control roll pinned aCis calcSkillSuccess / calcEffectSuccess.
                if (kind is not NpcSupportKind.Buff)
                {
                    var template = _game.Skills.Find(skill.SkillId);
                    if (template != null &&
                        template.TryLevelData(Math.Max(1, skill.Level), out var levelData))
                    {
                        FlagHostileSkillPvP(caster, target, now);
                        var victim = ResolveHostileAffectVictim(caster, target, template,
                            Rng(_combatRandom, caster), out _);
                        if (!RollDebuffLand(caster, victim, template, levelData, out _))
                            return;
                        target = victim;
                    }
                }
                int abnormal = skill.AbnormalLevel > 0 ? skill.AbnormalLevel : skill.Level;
                string slot = skill.Slot;
                if (slot.Length == 0)
                    slot = _game.Skills.Require(skill.SkillId).AbnormalType;
                ZoneAbnormals.Apply(
                    target.Abnormals,
                    skill.SkillId,
                    abnormal,
                    skill.AbnormalTimeSeconds,
                    now,
                    skill.Level,
                    slot,
                    effectorObjectId: caster.ObjectId);
                if (kind is NpcSupportKind.Immobilize or NpcSupportKind.Silence)
                    StopTimedMove(target);
                FanoutAbnormal(target);
                ZoneHotPathLogs.NpcSupportBuff(kind.ToString(), skill.SkillId, skill.Level, slot, target.ObjectId);
                break;
        }
    }

    /// <summary>Test hook: land an NPC debuff/support row on a target immediately (aCis reflect + raid rules).</summary>
    internal void TestApplyNpcDebuffSupport(ZoneEntity npc, ZoneEntity target, NpcAiSupportSkill skill, long now) =>
        ApplyNpcSupportEffect(npc, target, skill, NpcSupportKind.Debuff, now);

    /// <summary>
    /// Mobius <c>Npc.isSkillChance()</c>: <c>Rnd(100) &lt; Rnd(min, max)</c>. When true, try to cast
    /// instead of the melee swing.
    /// </summary>
    bool TryNpcSkillInsteadOfMelee(ZoneEntity npc, ZoneEntity player, long now)
    {
        if (npc.AiSkills is not { Count: > 0 } || npc.CastingUntilMs > now || npc.PendingHit != null)
            return false;
        int min = Math.Clamp(npc.MinSkillChance, 0, 100);
        int max = Math.Clamp(Math.Max(min, npc.MaxSkillChance), 0, 100);
        var rng = Rng(_combatRandom, npc);
        int threshold = min >= max ? min : min + rng.Next(max - min + 1);
        if (rng.Next(100) >= threshold)
            return false;

        var candidates = new List<(NpcAiSkill Skill, SkillCombatData Combat)>(npc.AiSkills.Count);
        foreach (var ai in npc.AiSkills)
        {
            if (!_skillCombat.TryGet(ai.SkillId, out var combat) || combat == null)
                continue;
            if (npc.SkillReuseUntilMs.TryGetValue(ai.SkillId, out long until) && until > now)
                continue;
            int level = Math.Clamp(ai.Level, 1, Math.Max(1, combat.Levels));
            int mp = combat.MpAt(level) + combat.MpInitialAt(level);
            if (npc.CurMp < mp)
                continue;
            int escape = Fineage.Game.Combat.CastRules.EscapeRange(combat.CastRange, combat.EffectRange);
            if (escape > 0
                && !ZoneCombat.Within(npc.X, npc.Y, player.X, player.Y, SkillCastReach(escape, npc, player)))
                continue;
            if (!CanSeeTarget(npc, player))
                continue;
            candidates.Add((new NpcAiSkill(ai.SkillId, level), combat));
        }
        if (candidates.Count == 0)
            return false;

        var pick = candidates[rng.Next(candidates.Count)];
        return CastNpcAttackSkill(npc, player, pick.Skill, pick.Combat, now);
    }

    bool CastNpcAttackSkill(ZoneEntity npc, ZoneEntity player, NpcAiSkill ai, SkillCombatData combat, long now)
    {
        int level = ai.Level;
        int mpInitial = combat.MpInitialAt(level);
        if (npc.CurMp < mpInitial + combat.MpAt(level))
            return false;

        npc.CurMp = Math.Max(0, npc.CurMp - mpInitial);
        var times = NpcCastTimes(npc, ai.SkillId, level);
        int hitTime = times.HitMs;
        int castTime = times.CastMs;
        int reuse = combat.ReuseDelayMs;
        if (reuse > 0)
            npc.SkillReuseUntilMs[ai.SkillId] = now + reuse;

        npc.Heading = ZoneCombat.HeadingFrom(npc.X, npc.Y, player.X, player.Y);
        FanoutNpcMagicSkillUse(npc, player, ai.SkillId, level, hitTime, reuse, castTime);
        npc.CastingUntilMs = now + castTime;
        bool ownedSummon = npc.Summon != null;
        if (ownedSummon)
            BeginSummonCastShots(npc);
        SetPendingHit(npc, new PendingSkillHit(player.ObjectId, 0, now + hitTime, combat, level)
        {
            SpiritshotAtEffect = -1
        });
        npc.NextMobAttackMs = npc.CastingUntilMs;
        ZoneHotPathLogs.NpcSkillCast(ai.SkillId, level, npc.NpcId, player.ObjectId, hitTime);
        if (hitTime == 0)
            ResolveNpcPendingHit(npc, now);
        return true;
    }

    void ResolveNpcPendingHit(ZoneEntity npc, long now)
    {
        var hit = npc.PendingHit;
        SetPendingHit(npc, null);
        if (hit == null || npc.Dead)
            return;
        if (!_byId.TryGetValue(hit.TargetId, out var target))
            return;

        // Support skills (heal/buff/debuff) carry Apply; attack skills carry Combat.
        if (hit.Apply is Action<ZoneEntity, long>)
        {
            // Mobius AREA_CORPSE_MOB and other deferred AoE: the stored target may be a corpse; Apply picks victims.
            if (target.Dead || target.CurHp <= 0)
            {
                if (_game.Skills.Find(hit.SkillId) is not { } applyTemplate ||
                    !IsCorpseMobSkill(applyTemplate))
                    return;
            }
            else if (hit.EscapeRange > 0
                     && !ZoneCombat.Within(npc.X, npc.Y, target.X, target.Y, SkillCastReach(hit.EscapeRange, npc, target)))
                return;
            if (!ReferenceEquals(npc, target) && !CanSeeTarget(npc, target))
                return;
            FanoutSkillLaunched(npc, hit.SkillId, hit.Level, target);
            if (npc.Summon != null)
                CaptureSummonEffectShots(npc);
            int spiritForEffect = -1;
            if (npc.Summon != null && _game.Skills.Find(hit.SkillId) is { } shotTpl &&
                ConsumesSpiritshotOnEffect(shotTpl))
                spiritForEffect = npc.SpiritshotCharge;
            Post(new SkillEffectMessage(npc.ObjectId, hit with { SpiritshotAtEffect = spiritForEffect }, now));
            return;
        }

        if (target.Dead)
            return;

        if (hit.Combat == null)
            return;
        bool summonCaster = npc.Summon != null;
        if (target.Kind != ZoneEntityKind.Player && !(summonCaster && target.Kind == ZoneEntityKind.Npc))
            return;

        int escape = Fineage.Game.Combat.CastRules.EscapeRange(hit.Combat.CastRange, hit.Combat.EffectRange);
        if (escape > 0 && !ZoneCombat.Within(npc.X, npc.Y, target.X, target.Y, SkillCastReach(escape, npc, target)))
            return;
        if (!CanSeeTarget(npc, target))
            return;

        bool ownedSummon = summonCaster;
        int spiritCap = 0;
        SkillHitRoll roll;
        if (ownedSummon && npc.Summon is { } st)
        {
            CaptureSummonEffectShots(npc);
            bool soulCap = hit.Combat.IsPhysical && st.EffectSoulshot;
            spiritCap = st.EffectSpiritshot;
            roll = RollNpcSkillDamage(npc, target, hit.Combat, hit.Level, soulCap, spiritCap, dischargeShots: false);
            CommitSummonCastShots(npc, hit.Combat);
        }
        else
            roll = RollNpcSkillDamage(npc, target, hit.Combat, hit.Level);
        int damage = roll.Damage;
        var template = _game.Skills.Find(hit.Combat.SkillId) ?? _game.Skills.Require(hit.Combat.SkillId);
        if (target.Kind == ZoneEntityKind.Player)
            FlagHostileSkillPvP(npc, target, now);
        var reflect = RollAcisSkillReflect(target, template, npc);
        var (resolvedDamage, magicRedirect, physicalVengeance) =
            ResolveSkillReflectDamage(npc, target, template, damage, reflect);
        int displayed = magicRedirect ? 0 : resolvedDamage;
        FanoutSkillHitLaunched(npc, hit.Combat.SkillId, hit.Level, target, displayed, roll.Flags);
        damage = resolvedDamage;
        ZoneHotPathLogs.NpcSkillHit(hit.Combat.SkillId, hit.Level, damage);
        if (target.Kind == ZoneEntityKind.Player)
            OnMonasterySpellFinished(npc, target, hit.Combat.SkillId, now);
        // The target may be owned by another region: HP, triggers, death land at the stage barrier.
        int spiritAtEffect = spiritCap > 0 ? spiritCap : 0;
        Post(new SkillDamageMessage(npc.ObjectId, target.ObjectId, damage, hit.Combat.SkillId, hit.Level, now,
            roll.Lethal, roll.Flags, spiritAtEffect, roll.AcisShieldDefense, reflect, magicRedirect,
            physicalVengeance));
    }

    /// <summary>
    /// The target side of an NPC skill hit (Mobius <c>onMagicHitTimer</c>): damage triggers, the summon-caster
    /// branches, HP, cast break and death. Runs where the target may be written: at the stage barrier
    /// (<see cref="SkillDamageMessage"/>) or anywhere a region body is not running.
    /// </summary>
    void ApplyNpcSkillDamage(ZoneEntity npc, ZoneEntity target, int damage, long now, int skillId = 0, int skillLevel = 1, byte flags = 0)
    {
        // Mobius onCreatureDamageReceived → TriggerSkillByDamage runs before the summon branch splits the victim kinds.
        if (damage > 0 && target.Kind == ZoneEntityKind.Player)
            RunDamageTriggers(target, npc, damage);
        bool summonCaster = npc.Summon != null;
        if (summonCaster)
        {
            var targetPc = CreditOf(target);
            if (targetPc.Kind == ZoneEntityKind.Player && OwnerOf(npc) is { } caster && !ReferenceEquals(caster, targetPc))
                UpdatePvPStatus(caster, targetPc, now);
            if (target.Summon != null)
            {
                if (skillId > 0 && damage > 0)
                    ApplyAcisDrainHeal(npc, target, damage, skillId, skillLevel);
                var summonLoss = DamageSummon(npc, target, damage, now);
                if (damage > 0 && OwnerOf(npc) is { } summonOwner)
                    QueueAttackerDamageLine(summonOwner, target, summonLoss.HpLoss, flags);
                return;
            }
            if (target.Kind == ZoneEntityKind.Npc)
            {
                if (skillId > 0 && damage > 0)
                    ApplyAcisDrainHeal(npc, target, damage, skillId, skillLevel);
                if (damage > 0)
                    DamageNpcBy(npc, target, damage, now);
                if (damage > 0 && OwnerOf(npc) is { } monsterOwner)
                    QueueAttackerDamageLine(monsterOwner, target, damage, flags);
                return;
            }
        }
        if (damage <= 0 || DuelBlocksHit(npc, target))
            return;

        if (skillId > 0 && damage > 0)
            ApplyAcisDrainHeal(npc, target, damage, skillId, skillLevel);
        var loss = ApplyTargetDamage(target, npc, damage);
        FanoutVitals(target, PlayerVitalsStatus(target));
        FanoutPlayableHitMessages(npc, target, loss, 0);
        target.CombatUntilUnixMs = now + ClanProtocol.CombatStanceMillis;
        // Mobius onCreatureDamageReceived → TriggerSkillByDamage (Mirage 445).
        RunDamageTriggers(target, npc, damage);
        if (target.CurHp > 0)
            MaybeBreakCast(target, damage);
        if (target.CurHp <= 0)
        {
            if (summonCaster)
                npc.Summon!.TargetId = 0;
            else
            {
                npc.HateList.Remove(target.ObjectId);
                SetAggroTarget(npc, MostHated(npc));
            }
            ApplyPlayerDeath(target, npc.ObjectId);
        }
    }

    /// <summary>
    /// Mobius NPC skill damage. Everything except the caster's own numbers comes from
    /// <see cref="DefenceAgainst"/>, so a monster hitting a player, a summon or another monster runs the same
    /// physical/magic formula the player cast path runs. A blow skill (NPC Mortal Blow, Cursed Blow, …) goes through
    /// <see cref="RollBlow"/> like a dagger blow does.
    /// </summary>
    internal SkillHitRoll RollNpcSkillDamage(
        ZoneEntity npc,
        ZoneEntity target,
        SkillCombatData combat,
        int level,
        bool? soulshotCaptured = null,
        int? spiritshotCaptured = null,
        bool dischargeShots = true)
    {
        npc.CurMp = Math.Max(0, npc.CurMp - combat.MpAt(level));
        double power = combat.PowerAt(level);
        bool ownedSummon = npc.Summon != null;
        var defence = DefenceAgainst(npc, target);
        if (!combat.IsPhysical)
        {
            double mDef = target.Kind == ZoneEntityKind.Player
                ? PlayerStats(target).MDef
                : StatMods(target).Apply(CombatStat.MDef, target.MDef > 0 ? target.MDef : Math.Max(1, target.Level) * 30d);
            int spiritCharge = spiritshotCaptured ?? (ownedSummon ? npc.SpiritshotCharge : npc.NpcSpiritshotCharged ? 1 : 0);
            double mAtk = Math.Max(1d, npc.MAtk) * ZoneCombat.SpiritshotMAtkMultiplier(spiritCharge);
            int magicLevel = combat.MagicLevelAt(level);
            if (magicLevel <= 0)
                magicLevel = npc.Level;
            int levelDepend = _game.Skills.Find(combat.SkillId) is { } npcMagicTpl ? npcMagicTpl.LevelDepend ?? 0 : 0;
            int npcMcrit = ZoneCombat.AcisMcritRatePermille(npc.MAtk > 0, witBonus: 1d);
            byte? acisShield = null;
            if (target.Kind == ZoneEntityKind.Player)
            {
                var magicShield = ZoneCombat.RollShield(Rng(_combatRandom, npc), defence.ShieldRate, attackerBow: false);
                acisShield = ZoneCombat.AcisShieldFromRoll(magicShield);
                if (magicShield == ZoneCombat.ShieldResult.Perfect)
                {
                    if (dischargeShots)
                        DischargeAndRechargeNpcSkillShots(npc, physical: false);
                    return new SkillHitRoll(1, ZoneCombat.HitFlagShield, AcisShieldDefense: acisShield);
                }
                if (magicShield == ZoneCombat.ShieldResult.Block)
                    mDef += defence.ShieldDef;
            }
            bool magicPvp = PlayableVsPlayableFor(npc, target);
            var magicPvpChannel = combat.Magic
                ? ZoneCombat.PvpDamageChannel.MagicalSkill
                : ZoneCombat.PvpDamageChannel.PhysicalSkill;
            double magicPvpMul = ZoneCombat.PvpAttackerDamageMultiplier(PvpAttackerMods(npc), magicPvpChannel, magicPvp);
            var npcRoll = new ZoneCombat.AcisMagicRollRequest(
                mAtk, mDef, power, npc.Level, target.Level, magicLevel, levelDepend, npcMcrit,
                CasterIsPlayer: false, ExpertiseWeaponPenalty: false, PvpAttackerMultiplier: magicPvpMul);
            var (damage, _) = ZoneCombat.RollAcisMagicDamage(Rng(_combatRandom, npc), npcRoll);
            if (dischargeShots)
                DischargeAndRechargeNpcSkillShots(npc, physical: false);
            byte flags = target.Kind == ZoneEntityKind.Player && acisShield == ZoneCombat.AcisShieldSucceed
                ? ZoneCombat.HitFlagShield
                : (byte)0;
            return new SkillHitRoll(damage, flags, AcisShieldDefense: acisShield);
        }

        bool ss = soulshotCaptured ?? (ownedSummon ? npc.SoulshotCharged : npc.NpcSoulshotCharged);
        // Mobius has no NPC-specific blow: a monster's FatalBlow/Backstab effect goes through the same
        // Formulas.calcBlowSuccess / calcBlowDamage with the monster's own P.Atk, STR and weapon type.
        if (combat.Kind == SkillDamageKind.Blow && combat.Blow is { } blow)
        {
            var blowRoll = RollBlow(npc, target, combat, level, blow, ss);
            if (dischargeShots)
                DischargeAndRechargeNpcSkillShots(npc, physical: true);
            return blowRoll;
        }
        // Mobius PhysicalAttack (no blow effect): calcPhysicalSkillEvasion then calcPhysDam.
        if (ZoneCombat.RollPhysicalSkillEvasion(Rng(_combatRandom, npc), defence.PSkillEvasion))
        {
            if (dischargeShots)
                DischargeAndRechargeNpcSkillShots(npc, physical: true);
            return new SkillHitRoll(0, (byte)(ZoneCombat.HitFlagMiss | (ss ? ZoneCombat.HitFlagSoulshot : 0)));
        }
        byte? acisPhysShield = null;
        double pDef = defence.PDef;
        if (target.Kind == ZoneEntityKind.Player)
        {
            var shield = ZoneCombat.RollShield(Rng(_combatRandom, npc), defence.ShieldRate, attackerBow: false);
            acisPhysShield = ZoneCombat.AcisShieldFromRoll(shield);
            if (shield == ZoneCombat.ShieldResult.Perfect)
            {
                if (dischargeShots)
                    DischargeAndRechargeNpcSkillShots(npc, physical: true);
                return new SkillHitRoll(1, (byte)(ZoneCombat.HitFlagShield | (ss ? ZoneCombat.HitFlagSoulshot : 0)),
                    AcisShieldDefense: acisPhysShield);
            }
            if (shield == ZoneCombat.ShieldResult.Block)
                pDef += defence.ShieldDef;
        }
        var (front, behind) = (ZoneCombat.IsInFrontOf(npc.X, npc.Y, target.X, target.Y, target.Heading),
            ZoneCombat.IsBehind(npc.X, npc.Y, target.X, target.Y, target.Heading));
        bool crit = ZoneCombat.RollSkillCrit(Rng(_combatRandom, npc), combat.BaseCritRate,
            StatBonus(PlayerClasses.StatBonuses, StatSlot.Str, npc.Str),
            defence.Mods.Apply(CombatStat.DefCritRate, 1d),
            defence.Mods.Apply(CombatStat.DefCritRateAdd, 0d));
        bool pvp = target.Kind == ZoneEntityKind.Player && PlayableVsPlayableFor(npc, target);
        double pvpMul = ZoneCombat.PvpAttackerDamageMultiplier(
            PvpAttackerMods(npc), ZoneCombat.PvpDamageChannel.PhysicalSkill, pvp);
        int physical = ZoneCombat.PhysicalSkillDamage(
            StatMods(npc).Apply(CombatStat.PAtk, npc.PAtk), pDef, power, ss, crit,
            StatMods(npc).Apply(CombatStat.CritDmg, 1d),
            proximity: ZoneCombat.ProximityBonus(front, behind),
            pvpAttackerMultiplier: pvpMul,
            targetDefenceMods: TargetDefenceMods(target),
            weaponVulnStat: NpcAttackerWeaponVulnStat(npc));
        physical = ApplyNpcRacePhysDamageMult(npc, target, physical);
        if (dischargeShots)
            DischargeAndRechargeNpcSkillShots(npc, physical: true);
        return new SkillHitRoll(physical, (byte)((ss ? ZoneCombat.HitFlagSoulshot : 0)
            | (crit ? ZoneCombat.HitFlagCrit : 0)
            | (acisPhysShield == ZoneCombat.AcisShieldSucceed ? ZoneCombat.HitFlagShield : 0)),
            AcisShieldDefense: acisPhysShield);
    }

    /// <summary>
    /// Mobius skill shot cycle: <c>Skill.activateSkill</c> discharges the skill's shot kind after its effects (hit or
    /// miss), then <c>Creature.onMagicHitTimer</c> calls <c>rechargeShots(useSoulShot, useSpiritShot)</c>.
    /// </summary>
    void DischargeAndRechargeNpcSkillShots(ZoneEntity npc, bool physical)
    {
        if (npc.Summon != null)
        {
            if (physical)
                npc.SoulshotCharged = false;
            else
                npc.SpiritshotCharge = 0;
            if (OwnerOf(npc) is { } owner)
                RechargeBeastShots(owner, physical: physical, magic: !physical);
            return;
        }
        if (physical)
            npc.NpcSoulshotCharged = false;
        else
            npc.NpcSpiritshotCharged = false;
        NpcRechargeShots(npc, physical: physical, magic: !physical);
    }

    void FanoutNpcMagicSkillUse(ZoneEntity npc, ZoneEntity target, int skillId, int level, int hitTime, int reuse, int castTime)
    {
        var netWatchers = ActorAudience(npc, target);
        if (netWatchers is { Count: > 0 })
        {
            NetBridge?.FanoutMagicSkillUse(netWatchers, new MagicSkillUseMsg
            {
                CasterObjectId = npc.ObjectId,
                CasterPos = npc.ToWorldPoint(),
                TargetObjectId = target.ObjectId,
                TargetPos = target.ToWorldPoint(),
                SkillId = skillId,
                SkillLevel = level,
                HitTimeMs = hitTime,
                ReuseDelayMs = reuse,
                CastTimeMs = castTime
            });
        }
    }

    /// <summary>Test hook: force a support cast (heal/buff/debuff) ignoring AI chance gates.</summary>
    internal bool CastNpcSupport(ZoneEntity npc, ZoneEntity target, NpcAiSupportSkill skill, string kind)
    {
        using (_affinity.Step())
        {
            var k = kind.ToLowerInvariant() switch
            {
                "heal" => NpcSupportKind.Heal,
                "buff" => NpcSupportKind.Buff,
                "debuff" => NpcSupportKind.Debuff,
                "immobilize" => NpcSupportKind.Immobilize,
                "silence" => NpcSupportKind.Silence,
                _ => throw new ArgumentOutOfRangeException(nameof(kind))
            };
            return CastNpcSupportSkill(npc, target, skill, k, NowUnixMs());
        }
    }

    /// <summary>Test hook: force Death Bomb (AoE + self-die) ignoring HP%/chance gates.</summary>
    internal bool CastNpcSuicide(ZoneEntity npc, ZoneEntity hateTarget, NpcAiSupportSkill skill)
    {
        using (_affinity.Step())
        {
            return CastNpcSuicideSkill(npc, hateTarget, skill, NowUnixMs());
        }
    }
}
