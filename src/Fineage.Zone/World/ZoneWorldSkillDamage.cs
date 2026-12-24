using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius attack skills: mpInitialConsume at cast start, mpConsume at launch; hit/cool time scaled by Cspd (magic)
/// or Pspd (physical) via calcAtkSpd; reuse ·333/speed; damage computed at hitTime (onMagicHitTimer).
/// </summary>
public sealed partial class ZoneWorld
{
    string? CastMobiusAttack(ZoneSession session, ZoneEntity player, ZoneEntity? target, int skillId, int level,
        SkillCombatData combat, SkillDefinition template, SkillLevelData levelData, long now)
    {
        var anim = target ?? player;
        int mpInitial = SkillMpCost(player, template, combat.MpInitialAt(level));
        int mpLaunch = SkillMpCost(player, template, combat.MpAt(level));
        if (player.CurMp < mpInitial + mpLaunch)
            return SkillProtocol.Mp;
        // Mobius checkDoCastConditions: NOT_ENOUGH_HP (23) instead of a self-kill from the skill's own price.
        if (player.CurHp <= levelData.HpConsume)
            return SkillProtocol.Hp;

        var ps = PlayerStats(player);
        // hit + cool of THIS rank from the skills.json template: the one source (skill-combat.json stores no timing, #1276).
        var times = ZoneCombat.SkillCast(template.HitTimeMsAt(level), template.CoolTimeMsAt(level), combat.Magic, ps.MAtkSpd, ps.PAtkSpd);
        int hitTime = times.HitMs;
        int reuse = SkillReuseMsFor(player, combat.Magic, combat.ReuseDelayMs);

        // Mobius beginCast order: the initial MP is taken and the reuse is booked, and only then the consumable leaves
        // the bag. The bag has already been checked in checkDoCastConditions (ConsumeItemBlocked in the dispatch), so a
        // short bag never reaches here; the destroy failing mid-step is the rare race Mobius answers with abortCast.
        player.CurMp = Math.Max(0, player.CurMp - mpInitial);
        // Mobius onMagicHitTimer takes hpConsume at hit time, next to the damage roll, not at cast start: an aborted
        // cast (Escape, interruption) costs no HP. checkDoCastConditions above already guaranteed CurHp > hpConsume.
        if (reuse > 0)
            player.SkillReuseUntilMs[skillId] = now + reuse;

        if (!ArmCastResources(session, player, template, levelData))
            return SkillProtocol.ItemConsume;

        var cast = new MagicSkillUseMsg
        {
            CasterObjectId = player.ObjectId,
            CasterPos = player.ToWorldPoint(),
            TargetObjectId = anim.ObjectId,
            TargetPos = anim.ToWorldPoint(),
            SkillId = skillId,
            SkillLevel = level,
            HitTimeMs = hitTime,
            CastTimeMs = times.CastMs,
            ReuseDelayMs = reuse
        };
        if (combat.OverHit && target?.Kind == ZoneEntityKind.Npc &&
            ZoneCombat.TakesNpcCombatDamage(target.NpcType, target.Attackable))
            ArmOverhit(target);

        StopForCast(player, anim, now);
        FanoutSkill(player, anim, cast, targetStatus: null, CasterMpStatus(player));

        // Mobius onMagicFinalizer: attack/stance only for isBad() (negative effectPoint, non-SELF target type).
        EnterCombatStanceOnCast(player, template, level, now);
        if (target != null)
            SetPlayerCombatTarget(session, player, target);
        player.CastingUntilMs = now + times.CastMs;
        var pending = new PendingSkillHit(target?.ObjectId ?? 0, 0, now + hitTime, combat, level)
        {
            HpConsume = Math.Max(0, levelData.HpConsume)
        };
        SetPendingHit(player, pending);
        ZoneHotPathLogs.SkillCast(skillId, level, combat.Kind.ToString(), hitTime, times.CoolMs, reuse);
        if (hitTime == 0)
            ResolvePendingHit(player, now);
        return null;
    }

    /// <summary>Damage for a Mobius attack skill at launch; consumes mpConsume and (physical) a charged soulshot.</summary>
    /// <summary>
    /// Mobius <c>Skill.getPower</c> DeathLink: <c>power * (2 - 2 * hp/maxHp)</c>. Full HP → 0; empty → 2×.
    /// </summary>
    internal static double DeathLinkPowerMul(int curHp, int maxHp) =>
        maxHp <= 0 ? 1d : Math.Max(0d, 2d - 2d * Math.Clamp(curHp, 0, maxHp) / (double)maxHp);

    /// <summary>
    /// One target row of a damage skill: the damage and the Interlude hit flags (miss = dodged / blow failed, crit,
    /// shield, soulshot) the client presents at the skill clip's AnimNotify_AttackShot / arrow arrival.
    /// <paramref name="Lethal"/> is the blow's Lethal effect on a player victim: Mobius sets CP (half) or CP and HP
    /// (full) to 1 instead of dealing that HP as damage, so it is applied at the barrier where the victim lives.
    /// </summary>
    internal readonly record struct SkillHitRoll(int Damage, byte Flags, ZoneCombat.LethalOutcome Lethal = ZoneCombat.LethalOutcome.None);

    /// <summary>One AoE cast: mpConsume and soulshot/spiritshot are captured on the first victim and reused for the rest.</summary>
    sealed class SkillCastResourceShare
    {
        public bool MpPaid;
        public bool ShotsCaptured;
        public bool Soulshot;
        public int Spiritshot;
    }

    SkillHitRoll RollSkillDamage(ZoneEntity player, ZoneEntity target, SkillCombatData combat, int level,
        bool consumeResources = true, SkillCastResourceShare? share = null)
    {
        var roll = RollSkillDamageCore(player, target, combat, level, consumeResources, share);
        // A damage skill's Lethal row (Lethal Shot 343: PhysicalAttack + Lethal) rolls against the HP the hit left and
        // travels beside the damage exactly as a blow's does: Mobius writes CP/HP on the victim (Lethal.java:76-106),
        // it never adds that HP to the damage number. The barrier applies it through ApplyLethalOutcome.
        if (combat.Blow == null)
            roll = roll with
            {
                Lethal = RollLethalFor(player, target, combat.FullLethal, combat.HalfLethal,
                    combat.MagicLevelAt(level), Math.Max(0, target.CurHp - roll.Damage))
            };
        return roll;
    }

    SkillHitRoll RollSkillDamageCore(ZoneEntity player, ZoneEntity target, SkillCombatData combat, int level,
        bool consumeResources, SkillCastResourceShare? share = null)
    {
        if (consumeResources)
        {
            if (share == null)
                player.CurMp = Math.Max(0, player.CurMp - SkillMpCost(player, _game.Skills.Find(combat.SkillId), combat.MpAt(level)));
            else if (!share.MpPaid)
            {
                player.CurMp = Math.Max(0, player.CurMp - SkillMpCost(player, _game.Skills.Find(combat.SkillId), combat.MpAt(level)));
                share.MpPaid = true;
            }
        }

        if (consumeResources && share != null && !share.ShotsCaptured)
        {
            if (combat.IsPhysical)
            {
                share.Soulshot = player.SoulshotCharged;
                player.SoulshotCharged = false;
            }
            else
            {
                share.Spiritshot = player.SpiritshotCharge;
                player.SpiritshotCharge = 0;
            }
            share.ShotsCaptured = true;
        }

        var ps = PlayerStats(player);
        double power = combat.PowerAt(level);
        if (_skillEffects.TryGet(combat.SkillId, out var deathRows) && RowsHave(deathRows, "DeathLink"))
            power *= DeathLinkPowerMul(player.CurHp, player.MaxHp);
        if (!combat.IsPhysical)
        {
            double mDef = StatMods(target).Apply(CombatStat.MDef, target.MDef > 0 ? target.MDef : Math.Max(1, target.Level) * 30d);
            // Mobius calcMagicDam: blessed spiritshot ×4 M.Atk, spiritshot ×2; the charge fires on this cast.
            int spirit = share != null
                ? share.Spiritshot
                : (consumeResources ? player.SpiritshotCharge : 0);
            if (consumeResources && share == null)
            {
                player.SpiritshotCharge = 0;
                if (spirit > 0)
                    RechargeAutoShots(player);
            }
            double mAtk = ps.MAtkPrecise * ZoneCombat.SpiritshotMAtkMultiplier(spirit);
            // Mobius skill magicLevel (skill-combat.json); missing table → attacker level.
            int magicLevel = combat.MagicLevelAt(level);
            if (magicLevel <= 0)
                magicLevel = player.Level;
            // Mobius calcMagicDam: a shield block adds sDef to mDef, a perfect block deals 1.
            var targetDefence = DefenceAgainst(player, target);
            var magicShield = ZoneCombat.RollShield(Rng(_combatRandom, player), targetDefence.ShieldRate,
                ps.Weapon == Fineage.Game.WeaponType.Bow);
            if (magicShield == ZoneCombat.ShieldResult.Perfect)
                return new SkillHitRoll(1, ZoneCombat.HitFlagShield);
            if (magicShield == ZoneCombat.ShieldResult.Block)
                mDef += targetDefence.ShieldDef;
            int randomPercent = ZoneCombat.MagicRandomPercent(
                ps.Weapon != Fineage.Game.WeaponType.None, ps.RandomDamage, player.Level);
            var (damage, outcome) = ZoneCombat.RollMagicDamage(Rng(_combatRandom, player), mAtk, mDef, power,
                player.Level, magicLevel, target.Level, ps.MCritRate,
                targetIsPlayer: target.Kind == ZoneEntityKind.Player, magicCritDmg: ps.MagicCritDmg,
                randomPercent: randomPercent);
            if (player.Session != null)
                MagicOutcomeNotice(player.Session, target, combat, outcome);
            return new SkillHitRoll(damage, (byte)(
                (outcome == ZoneCombat.MagicOutcome.Critical ? ZoneCombat.HitFlagCrit : 0)
                | (magicShield == ZoneCombat.ShieldResult.Block ? ZoneCombat.HitFlagShield : 0)));
        }

        bool ss = share != null
            ? share.Soulshot
            : player.SoulshotCharged;
        if (consumeResources && share == null)
        {
            player.SoulshotCharged = false;
            if (ss)
                RechargeAutoShots(player);
        }
        byte ssFlag = ss ? ZoneCombat.HitFlagSoulshot : (byte)0;
        // FatalBlow / Backstab run calcPhysicalSkillEvasion inside their own calcSuccess, and the Lethal effect of the
        // same skill still rolls afterwards (each instant effect succeeds on its own), so a blow owns its evasion roll.
        if (combat.Kind == SkillDamageKind.Blow && combat.Blow is { } blow)
            return RollBlow(player, target, combat, level, blow, ss);
        var defence = DefenceAgainst(player, target);
        // Mobius calcPhysicalSkillEvasion on PhysicalAttack / FatalBlow / Backstab / EnergyAttack.
        if (ZoneCombat.RollPhysicalSkillEvasion(Rng(_combatRandom, player), defence.PSkillEvasion))
        {
            if (player.Session != null)
                ShotNotice(player.Session, SysMsgSkillDodged, $"{target.Name} dodges the attack.");
            return new SkillHitRoll(0, (byte)(ZoneCombat.HitFlagMiss | ssFlag));
        }
        double pDef = defence.PDef;
        var shield = ZoneCombat.RollShield(Rng(_combatRandom, player), defence.ShieldRate,
            ps.Weapon == Fineage.Game.WeaponType.Bow);
        if (shield == ZoneCombat.ShieldResult.Perfect)
            return new SkillHitRoll(1, (byte)(ZoneCombat.HitFlagShield | ssFlag));
        if (shield == ZoneCombat.ShieldResult.Block)
            pDef += defence.ShieldDef;
        double str = EffectiveAttributes(player).StrBonus;
        bool crit = ZoneCombat.RollSkillCrit(Rng(_combatRandom, player), combat.BaseCritRate, str);
        if (crit && player.Session != null)
            ShotNotice(player.Session, SysMsgCriticalHit, "Critical hit!");
        var defenceTraits = target.Kind == ZoneEntityKind.Npc ? target.DefenceTraits : null;
        var attackTraits = AttackTraitCatalog.FromAbnormals(player.Abnormals.Select(a => (a.Id, a.SkillLevel)));
        // Mobius calcPhysDam crit branch reads CRITICAL_DAMAGE_POS without halving it (only blow/backstab halve).
        var position = ZoneCombat.PositionOf(player.X, player.Y, target.X, target.Y, target.Heading);
        var positional = SkillStatEffects.CollectPositional(_statEffects, player.Abnormals, position);
        double critDamageMod = positional.IsEmpty
            ? ps.CritDmg
            : ps.CritDmg * positional.Apply(CombatStat.CritDmgPos, 1d);
        int physical = ZoneCombat.PhysicalSkillDamage(ps.PAtkPrecise, pDef, power, ss, crit, critDamageMod,
            ZoneCombat.AttackTraitBonus(ps.Weapon, defenceTraits, attackTraits), ps.CritDmgAdd,
            ZoneCombat.ProximityBonus(position));
        return new SkillHitRoll(physical, (byte)(ssFlag
            | (crit ? ZoneCombat.HitFlagCrit : 0)
            | (shield == ZoneCombat.ShieldResult.Block ? ZoneCombat.HitFlagShield : 0)));
    }

    public const int SysMsgCriticalHit = 44;
    public const int SysMsgResisted = 139;
    public const int SysMsgAttackFailed = 158;
    public const int SysMsgMagicCritical = 1280;
    /// <summary>Mobius <c>C1_DODGES_THE_ATTACK</c> (physical skill evasion).</summary>
    public const int SysMsgSkillDodged = 1999;

    void MagicOutcomeNotice(ZoneSession session, ZoneEntity target, SkillCombatData combat, ZoneCombat.MagicOutcome outcome)
    {
        switch (outcome)
        {
            case ZoneCombat.MagicOutcome.Critical:
                ShotNotice(session, SysMsgMagicCritical, "Magic Critical Hit!");
                break;
            case ZoneCombat.MagicOutcome.HalfFail:
                ShotNotice(session, SysMsgAttackFailed, "Your attack has failed.");
                break;
            case ZoneCombat.MagicOutcome.Resisted:
                ShotNotice(session, SysMsgResisted, $"{target.Name} has resisted your {combat.Name}.");
                break;
        }
    }

    /// <summary>
    /// Mobius <c>onMagicHitTimer</c> for AURA / FRONT_AREA / AREA damage skills: one roll and damage application per
    /// <see cref="HostileAffectTargets"/> victim, one <c>MagicSkillLaunched</c> with every row, mpConsume once.
    /// </summary>
    void ResolveHostileAreaSkillDamage(ZoneEntity player, PendingSkillHit hit, SkillDefinition template, long now)
    {
        var combat = hit.Combat!;
        ZoneEntity? primary = null;
        if (hit.TargetId > 0 && _byId.TryGetValue(hit.TargetId, out var picked) && picked.CurHp > 0 &&
            picked.Kind is ZoneEntityKind.Npc or ZoneEntityKind.Player)
            primary = picked;

        if (IsAreaTarget(template) && (primary == null || primary.Dead || primary.CurHp <= 0))
        {
            AbortCast(player, "area-primary-gone", notify: false);
            return;
        }

        if (IsAreaTarget(template) && primary != null)
        {
            int escape = Fineage.Game.Combat.CastRules.EscapeRange(combat.CastRange, combat.EffectRange);
            if (escape > 0 &&
                !ZoneCombat.Within(player.X, player.Y, primary.X, primary.Y, SkillCastReach(escape, player, primary)))
            {
                AbortCast(player, "escaped", notify: false);
                return;
            }

            if (!CanSeeTarget(player, primary))
            {
                AbortCast(player, "no-los", notify: false);
                return;
            }
        }

        PayCastHpAtHit(player, hit);
        var victims = HostileAffectTargets(player, primary, template, hit.Level);
        if (victims.Count == 0)
        {
            PaySkillMpConsumeAtHit(player, combat, hit.Level);
            FanoutSkillLaunched(player, combat.SkillId, hit.Level, [], []);
            ApplyFocusEnergyAfterCombatHit(player, combat.SkillId, hit.Level);
            return;
        }

        var rows = new SkillHitRow[victims.Count];
        var share = new SkillCastResourceShare();
        bool consumeResources = true;
        for (int i = 0; i < victims.Count; i++)
        {
            var victim = victims[i];
            var roll = RollSkillDamage(player, victim, combat, hit.Level, consumeResources, share);
            consumeResources = false;
            rows[i] = new SkillHitRow(victim.ObjectId, roll.Damage, roll.Flags);
            if (roll.Damage > 0)
                QueueAttackerDamageLine(player, victim, roll.Damage);
            Post(new SkillDamageMessage(player.ObjectId, victim.ObjectId, roll.Damage, combat.SkillId, hit.Level, now,
                roll.Lethal));
            if (victim.Summon == null && (roll.Damage > 0 || victim.Kind == ZoneEntityKind.Npc) &&
                template.AppliesAbnormal && template.TryLevelData(hit.Level, out _))
                Post(new AbnormalApplyMessage(player.ObjectId, victim.ObjectId, combat.SkillId, hit.Level, now));
        }

        if (share.ShotsCaptured && (share.Soulshot || share.Spiritshot > 0))
            RechargeAutoShots(player);

        FanoutSkillLaunched(player, combat.SkillId, hit.Level, victims.ToArray(), rows);
        ApplyFocusEnergyAfterCombatHit(player, combat.SkillId, hit.Level);
        ZoneHotPathLogs.MobSkillHit(combat.SkillId, hit.Level, victims[0].ObjectId, rows[0].Damage);
    }

    void PaySkillMpConsumeAtHit(ZoneEntity player, SkillCombatData combat, int level)
    {
        player.CurMp = Math.Max(0, player.CurMp - SkillMpCost(player, _game.Skills.Find(combat.SkillId), combat.MpAt(level)));
    }
}
