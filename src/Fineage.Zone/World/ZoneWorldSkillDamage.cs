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
        int mpInitial = SkillMpInitialCost(player, template, levelData);
        int mpLaunch = SkillMpLaunchCost(player, template, levelData);
        if (player.CurMp < mpInitial + mpLaunch)
            return SkillProtocol.Mp;
        // Mobius checkDoCastConditions: NOT_ENOUGH_HP (23) instead of a self-kill from the skill's own price.
        if (player.CurHp <= levelData.HpConsume)
            return SkillProtocol.Hp;

        var ps = PlayerStats(player);
        bool spiritAtStart = combat.Magic && ZoneCombat.ShotCastRules.SpiritshotCastSpeedAtStart(player.SpiritshotCharge);
        bool effectWhileCasting = ZoneCombat.ShotCastRules.EffectWhileCasting(template, SignetSkillIds);
        var times = ZoneCombat.AcisPlayerSkillCastTimes(
            template.HitTimeMsAt(level),
            template.CoolTimeMsAt(level),
            combat.Magic,
            ps.MAtkSpd,
            ps.PAtkSpd,
            spiritAtStart,
            template.StaticHitTime,
            effectWhileCasting);
        int hitTime = times.HitMs;
        int reuse = SkillReuseMsFor(player, template, combat.Magic, combat.ReuseDelayMs);
        int castMs = times.CastMs;

        // Mobius beginCast ~1850: setCastingNow before reuse/MP/consumable (Creature.java @ e4b90cdf).
        player.CastingUntilMs = now + castMs;

        // Mobius beginCast order: reuse delay booked, initial MP taken + StatusUpdate, then consumable destroy.
        if (reuse > 0)
            player.SkillReuseUntilMs[skillId] = now + reuse;

        if (mpInitial > 0)
            player.CurMp = Math.Max(0, player.CurMp - mpInitial);

        if (!ArmCastResources(session, player, template, levelData))
            return FailCastStartAfterMobiusEconomy(session, player, castAnimationVisible: true);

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
        player.CastingUntilMs = now + castMs;
        var pending = new PendingSkillHit(target?.ObjectId ?? 0, 0, now + hitTime, combat, level)
        {
            HpConsume = Math.Max(0, levelData.HpConsume),
            ChargeLaunchMp = true,
            TargetWireGeneration = target != null ? RequireWireGeneration(target) : 0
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
    internal readonly record struct SkillHitRoll(
        int Damage,
        byte Flags,
        ZoneCombat.LethalOutcome Lethal = ZoneCombat.LethalOutcome.None,
        byte? AcisShieldDefense = null);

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
                Lethal = RollLethalFor(player, target, combat.FullLethalAt(level), combat.HalfLethalAt(level),
                    combat.MagicLevelAt(level), Math.Max(0, target.CurHp - roll.Damage))
            };
        return roll;
    }

    SkillHitRoll RollSkillDamageCore(ZoneEntity player, ZoneEntity target, SkillCombatData combat, int level,
        bool consumeResources, SkillCastResourceShare? share = null)
    {
        if (consumeResources && share == null)
            throw new InvalidOperationException(
                $"skill {combat.SkillId} lv{level}: RollSkillDamage with consumeResources requires SkillCastResourceShare (prevents free soul/spirit shots)");

        if (consumeResources && share != null && !share.MpPaid)
            throw new InvalidOperationException(
                $"skill {combat.SkillId} lv{level}: launch MP must be paid before RollSkillDamage (onMagicHitTimer)");

        if (consumeResources && share != null && !share.ShotsCaptured)
        {
            if (combat.IsPhysical)
                share.Soulshot = player.SoulshotCharged;
            else if (_game.Skills.Find(combat.SkillId) is { } shotTpl &&
                     ConsumesSpiritshotOnEffect(shotTpl))
                share.Spiritshot = player.SpiritshotCharge;
            share.ShotsCaptured = true;
        }

        var ps = PlayerStats(player);
        double power = combat.PowerAt(level);
        if (_skillEffects.TryGet(combat.SkillId, out var deathRows) && RowsHave(deathRows, "DeathLink"))
            power *= DeathLinkPowerMul(player.CurHp, player.MaxHp);
        if (!combat.IsPhysical)
        {
            double mDef = StatMods(target).Apply(CombatStat.MDef, target.MDef > 0 ? target.MDef : Math.Max(1, target.Level) * 30d);
            // aCis calcMagicDam: blessed spiritshot ×4 M.Atk, spiritshot ×2; the charge fires on this cast.
            int spirit = share?.Spiritshot ?? 0;
            double mAtk = ps.MAtkPrecise * ZoneCombat.SpiritshotMAtkMultiplier(spirit);
            int magicLevel = combat.MagicLevelAt(level);
            if (magicLevel <= 0)
                magicLevel = player.Level;
            int levelDepend = _game.Skills.Find(combat.SkillId) is { } magicTpl ? magicTpl.LevelDepend ?? 0 : 0;
            // aCis calcMagicDam: a shield block adds sDef to mDef, a perfect block deals 1.
            var targetDefence = DefenceAgainst(player, target);
            var magicShield = ZoneCombat.RollShield(Rng(_combatRandom, player), targetDefence.ShieldRate,
                ps.Weapon == Fineage.Game.WeaponType.Bow);
            byte acisMagicShield = ZoneCombat.AcisShieldFromRoll(magicShield);
            if (magicShield == ZoneCombat.ShieldResult.Perfect)
                return new SkillHitRoll(1, ZoneCombat.HitFlagShield, AcisShieldDefense: acisMagicShield);
            if (magicShield == ZoneCombat.ShieldResult.Block)
                mDef += targetDefence.ShieldDef;
            int randomPercent = ZoneCombat.MagicRandomPercent(
                ps.Weapon != Fineage.Game.WeaponType.None, ps.RandomDamage, player.Level);
            bool pvp = PlayableVsPlayableFor(player, target);
            var pvpChannel = combat.Magic
                ? ZoneCombat.PvpDamageChannel.MagicalSkill
                : ZoneCombat.PvpDamageChannel.PhysicalSkill;
            double pvpMul = ZoneCombat.PvpAttackerDamageMultiplier(PvpAttackerMods(player), pvpChannel, pvp);
            var roll = new ZoneCombat.AcisMagicRollRequest(
                mAtk, mDef, power, player.Level, target.Level, magicLevel, levelDepend, ps.MCritRate,
                CasterIsPlayer: true, player.WeaponGradePenalty > 0,
                randomPercent, pvpMul);
            var (damage, outcome) = ZoneCombat.RollAcisMagicDamage(Rng(_combatRandom, player), roll);
            if (_game.Skills.Find(combat.SkillId) is { Element: { Length: > 0 } elementName } &&
                ZoneCombat.TryParseAcisElement(elementName, out byte combatElement))
            {
                double elemFactor = ZoneCombat.AcisElementalFactor(player, target, combatElement, StatMods, p => PlayerStats(p));
                damage = Math.Max(0, (int)Math.Round(damage * Math.Max(0, elemFactor)));
            }
            var skillTpl = _game.Skills.Find(combat.SkillId);
            if (player.Session != null)
                MagicOutcomeNotice(player.Session, target, combat, outcome, skillTpl?.IsAcisDrain == true);
            if (target.Session != null && outcome is ZoneCombat.MagicOutcome.HalfFail or ZoneCombat.MagicOutcome.Resisted)
                MagicFailTargetNotice(target.Session, player, outcome, skillTpl?.IsAcisDrain == true);
            return new SkillHitRoll(damage, (byte)(
                (outcome == ZoneCombat.MagicOutcome.Critical ? ZoneCombat.HitFlagCrit : 0)
                | (magicShield == ZoneCombat.ShieldResult.Block ? ZoneCombat.HitFlagShield : 0)),
                AcisShieldDefense: acisMagicShield);
        }

        bool ss = share != null
            ? share.Soulshot
            : player.SoulshotCharged;
        // Soulshot spend + recharge lands after the whole cast (see ResolvePendingHit / area handler).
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
        byte acisShield = ZoneCombat.AcisShieldFromRoll(shield);
        if (shield == ZoneCombat.ShieldResult.Perfect)
            return new SkillHitRoll(1, (byte)(ZoneCombat.HitFlagShield | ssFlag), AcisShieldDefense: acisShield);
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
        var positional = PlayerSwingPositionalMods(player, position);
        double critDamageMod = positional.IsEmpty
            ? ps.CritDmg
            : ps.CritDmg * positional.Apply(CombatStat.CritDmgPos, 1d);
        bool pvpPhys = PlayableVsPlayableFor(player, target);
        double pvpPhysMul = ZoneCombat.PvpAttackerDamageMultiplier(
            PvpAttackerMods(player), ZoneCombat.PvpDamageChannel.PhysicalSkill, pvpPhys);
        int physical = ZoneCombat.PhysicalSkillDamage(ps.PAtkPrecise, pDef, power, ss, crit, critDamageMod,
            ZoneCombat.AttackTraitBonus(ps.Weapon, defenceTraits, attackTraits), ps.CritDmgAdd,
            ZoneCombat.ProximityBonus(position), pvpPhysMul,
            TargetDefenceMods(target), PlayerWeaponVulnStat(player));
        physical = ApplyNpcRacePhysDamageMult(player, target, physical);
        return new SkillHitRoll(physical, (byte)(ssFlag
            | (crit ? ZoneCombat.HitFlagCrit : 0)
            | (shield == ZoneCombat.ShieldResult.Block ? ZoneCombat.HitFlagShield : 0)),
            AcisShieldDefense: acisShield);
    }

    public const int SysMsgCriticalHit = 44;
    public const int SysMsgResisted = 139;
    public const int SysMsgAttackFailed = 158;
    /// <summary>aCis <c>SystemMessageId.RESISTED_S1_MAGIC</c> (victim).</summary>
    public const int SysMsgTargetResistedMagic = 159;
    /// <summary>aCis <c>SystemMessageId.DRAIN_HALF_SUCCESFUL</c>.</summary>
    public const int SysMsgDrainHalfSuccessful = 2164;
    /// <summary>aCis <c>SystemMessageId.RESISTED_S1_DRAIN</c> (victim).</summary>
    public const int SysMsgTargetResistedDrain = 2165;
    public const int SysMsgMagicCritical = 1280;
    /// <summary>Mobius <c>C1_DODGES_THE_ATTACK</c> (physical skill evasion).</summary>
    public const int SysMsgSkillDodged = 1999;

    void MagicOutcomeNotice(
        ZoneSession session,
        ZoneEntity target,
        SkillCombatData combat,
        ZoneCombat.MagicOutcome outcome,
        bool isDrain)
    {
        switch (outcome)
        {
            case ZoneCombat.MagicOutcome.Critical:
                ShotNotice(session, SysMsgMagicCritical, "Magic Critical Hit!");
                break;
            case ZoneCombat.MagicOutcome.HalfFail:
                ShotNotice(session, isDrain ? SysMsgDrainHalfSuccessful : SysMsgAttackFailed,
                    isDrain ? "Drain was only half successful." : "Your attack has failed.");
                break;
            case ZoneCombat.MagicOutcome.Resisted:
                ShotNotice(session, SysMsgResisted, $"{target.Name} has resisted your {combat.Name}.");
                break;
        }
    }

    void MagicFailTargetNotice(ZoneSession targetSession, ZoneEntity attacker, ZoneCombat.MagicOutcome outcome, bool isDrain)
    {
        if (outcome == ZoneCombat.MagicOutcome.HalfFail)
            return;
        ShotNotice(targetSession, isDrain ? SysMsgTargetResistedDrain : SysMsgTargetResistedMagic,
            isDrain
                ? $"You resisted {attacker.Name}'s drain."
                : $"You resisted {attacker.Name}'s magic.");
    }

    /// <summary>
    /// Mobius <c>onMagicHitTimer</c> for AURA / FRONT_AREA / AREA damage skills: one roll and damage application per
    /// <see cref="HostileAffectTargets"/> victim, one <c>MagicSkillLaunched</c> with every row, mpConsume once.
    /// </summary>
    void ResolveHostileAreaSkillDamage(ZoneEntity player, PendingSkillHit hit, SkillDefinition template, long now)
    {
        var combat = hit.Combat!;
        bool areaCorpse = SkillDefinition.IsAreaCorpseMobTarget(template.TargetType);
        ZoneEntity? primary = null;
        if (hit.TargetId > 0 && _byId.TryGetValue(hit.TargetId, out var picked))
        {
            if (areaCorpse)
            {
                if (IsNpcCorpse(picked, now) && CorpseIdentityStillValid(picked, hit.TargetWireGeneration))
                    primary = picked;
            }
            else if (picked.CurHp > 0 && picked.Kind is ZoneEntityKind.Npc or ZoneEntityKind.Player)
                primary = picked;
        }

        if (areaCorpse)
        {
            if (primary == null)
            {
                AbortCast(player, "corpse-gone", notify: false);
                return;
            }
        }
        else if (IsAreaTarget(template) && (primary == null || primary.Dead || primary.CurHp <= 0))
        {
            AbortCast(player, "area-primary-gone", notify: false);
            return;
        }

        if ((IsAreaTarget(template) || areaCorpse) && primary != null)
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

        if (hit.ChargeLaunchMp)
        {
            if (!template.TryLevelData(hit.Level, out var levelData))
                throw Fineage.Game.RequiredData.Required.Missing(
                    Fineage.Game.RequiredData.RequiredDataKind.Skill, template.SkillId,
                    $"skill {template.SkillId} missing lv{hit.Level}");
            if (!TryPaySkillLaunchMpAtHit(player, template, levelData))
                return;
        }

        PayCastHpAtHit(player, hit);
        var victims = HostileAffectTargets(player, primary, template, hit.Level);
        var share = new SkillCastResourceShare { MpPaid = true };
        if (_game.Skills.Find(combat.SkillId) is { } areaTpl &&
            ConsumesSpiritshotOnEffect(areaTpl))
        {
            share.Spiritshot = player.SpiritshotCharge;
            share.ShotsCaptured = true;
        }

        if (victims.Count == 0)
        {
            if (share.ShotsCaptured)
                DischargeCastShots(player, share.Soulshot, share.Spiritshot, template);
            FanoutSkillLaunched(player, combat.SkillId, hit.Level, [], []);
            ApplyFocusEnergyAfterCombatHit(player, combat.SkillId, hit.Level);
            return;
        }

        var rows = new SkillHitRow[victims.Count];
        bool consumeResources = true;
        for (int i = 0; i < victims.Count; i++)
        {
            var victim = victims[i];
            var roll = RollSkillDamage(player, victim, combat, hit.Level, consumeResources, share);
            consumeResources = false;
            if (victim.Kind == ZoneEntityKind.Player)
                FlagHostileSkillPvP(player, victim, now);
            var reflect = RollAcisSkillReflect(victim, template, player);
            var (damage, magicRedirect, physicalVengeance) =
                ResolveSkillReflectDamage(player, victim, template, roll.Damage, reflect);
            int displayed = magicRedirect ? 0 : damage;
            rows[i] = new SkillHitRow(victim.ObjectId, displayed, roll.Flags);
            if (damage > 0 && victim.Kind != ZoneEntityKind.Player && !magicRedirect)
                QueueAttackerDamageLine(player, victim, damage, roll.Flags);
            Post(new SkillDamageMessage(player.ObjectId, victim.ObjectId, damage, combat.SkillId, hit.Level, now,
                roll.Lethal, roll.Flags, 0, roll.AcisShieldDefense, reflect, magicRedirect, physicalVengeance));
            if (victim.Summon == null && (damage > 0 || victim.Kind == ZoneEntityKind.Npc) &&
                template.AppliesAbnormal && template.TryLevelData(hit.Level, out _))
                Post(new AbnormalApplyMessage(player.ObjectId, victim.ObjectId, combat.SkillId, hit.Level, now,
                    share.Spiritshot, roll.AcisShieldDefense, reflect));
        }

        if (share.ShotsCaptured)
            DischargeCastShots(player, share.Soulshot, share.Spiritshot, template);

        FanoutSkillLaunched(player, combat.SkillId, hit.Level, victims.ToArray(), rows);
        ApplyFocusEnergyAfterCombatHit(player, combat.SkillId, hit.Level);
        ZoneHotPathLogs.MobSkillHit(combat.SkillId, hit.Level, victims[0].ObjectId, rows[0].Damage);
        if (areaCorpse && primary != null)
            TryConsumeBodyForSkill(combat.SkillId, primary);
    }

}
