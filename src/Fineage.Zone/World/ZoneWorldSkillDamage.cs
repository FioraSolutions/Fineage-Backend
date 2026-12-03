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
    string? CastMobiusAttack(ZoneSession session, ZoneEntity player, ZoneEntity target, int skillId, int level,
        SkillCombatData combat, SkillDefinition template, SkillLevelData levelData, long now)
    {
        int mpInitial = SkillMpCost(player, template, combat.MpInitialAt(level));
        int mpLaunch = SkillMpCost(player, template, combat.MpAt(level));
        if (player.CurMp < mpInitial + mpLaunch)
            return SkillProtocol.Mp;
        // Mobius checkDoCastConditions: NOT_ENOUGH_HP (23) instead of a self-kill from the skill's own price.
        if (player.CurHp <= levelData.HpConsume)
            return SkillProtocol.Hp;

        var ps = PlayerStats(player);
        int hitTime = ZoneCombat.SkillTimeMs(combat.HitTimeMs, combat.Magic, ps.MAtkSpd, ps.PAtkSpd);
        int coolTime = ZoneCombat.SkillTimeMs(combat.CoolTimeMs, combat.Magic, ps.MAtkSpd, ps.PAtkSpd);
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
            TargetObjectId = target.ObjectId,
            SkillId = skillId,
            SkillLevel = level,
            HitTimeMs = hitTime,
            ReuseDelayMs = reuse
        };
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, CasterMpStatus(player));

        // Mobius onMagicFinalizer: attack/stance only for isBad() (negative effectPoint, non-SELF target type).
        EnterCombatStanceOnCast(player, template, level, now);
        session.SelectedTargetId = target.ObjectId;
        player.CastingUntilMs = now + hitTime + coolTime;
        var pending = new PendingSkillHit(target.ObjectId, 0, now + hitTime, combat, level)
        {
            HpConsume = Math.Max(0, levelData.HpConsume)
        };
        SetPendingHit(player, pending);
        ZoneHotPathLogs.SkillCast(skillId, level, combat.Kind.ToString(), hitTime, coolTime, reuse);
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
    /// </summary>
    internal readonly record struct SkillHitRoll(int Damage, byte Flags);

    SkillHitRoll RollSkillDamage(ZoneEntity player, ZoneEntity target, SkillCombatData combat, int level, bool consumeResources = true)
    {
        var roll = RollSkillDamageCore(player, target, combat, level, consumeResources);
        // Lethal Shot (343): PhysicalDamage + Lethal. Blow skills roll their own Lethal inside RollBlow.
        if (combat.IsPhysical && combat.Blow == null && (combat.FullLethal > 0 || combat.HalfLethal > 0))
            roll = roll with { Damage = roll.Damage + RollSkillLethal(player, target, combat, level, roll.Damage) };
        return roll;
    }

    SkillHitRoll RollSkillDamageCore(ZoneEntity player, ZoneEntity target, SkillCombatData combat, int level, bool consumeResources)
    {
        if (consumeResources)
            player.CurMp = Math.Max(0, player.CurMp - SkillMpCost(player, _game.Skills.Find(combat.SkillId), combat.MpAt(level)));
        var ps = PlayerStats(player);
        double power = combat.PowerAt(level);
        if (_skillEffects.TryGet(combat.SkillId, out var deathRows) && RowsHave(deathRows, "DeathLink"))
            power *= DeathLinkPowerMul(player.CurHp, player.MaxHp);
        if (!combat.IsPhysical)
        {
            double mDef = StatMods(target).Apply(CombatStat.MDef, target.MDef > 0 ? target.MDef : Math.Max(1, target.Level) * 30d);
            // Mobius calcMagicDam: blessed spiritshot ×4 M.Atk, spiritshot ×2; the charge fires on this cast.
            int spirit = consumeResources ? player.SpiritshotCharge : 0;
            if (consumeResources)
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
            var magicShield = ZoneCombat.RollShield(Rng(_combatRandom, player),
                ShieldRateInArc(target, player, NpcShieldRate(target), 0),
                ps.Weapon == Fineage.Game.WeaponType.Bow);
            if (magicShield == ZoneCombat.ShieldResult.Perfect)
                return new SkillHitRoll(1, ZoneCombat.HitFlagShield);
            if (magicShield == ZoneCombat.ShieldResult.Block)
                mDef += target.ShieldDef;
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

        bool ss = player.SoulshotCharged;
        player.SoulshotCharged = false;
        byte ssFlag = ss ? ZoneCombat.HitFlagSoulshot : (byte)0;
        if (ss)
            RechargeAutoShots(player);
        // FatalBlow / Backstab run calcPhysicalSkillEvasion inside their own calcSuccess, and the Lethal effect of the
        // same skill still rolls afterwards (each instant effect succeeds on its own), so a blow owns its evasion roll.
        if (combat.Kind == SkillDamageKind.Blow && combat.Blow is { } blow)
            return RollBlow(player, target, combat, level, blow, ps, ss);
        // Mobius calcPhysicalSkillEvasion on PhysicalAttack / FatalBlow / Backstab / EnergyAttack.
        double targetEvas = (target.Kind == ZoneEntityKind.Player ? PlayerStatMods(target) : StatMods(target))
            .Apply(CombatStat.PSkillEvasion, 0d);
        if (ZoneCombat.RollPhysicalSkillEvasion(Rng(_combatRandom, player), targetEvas))
        {
            if (player.Session != null)
                ShotNotice(player.Session, SysMsgSkillDodged, $"{target.Name} dodges the attack.");
            return new SkillHitRoll(0, (byte)(ZoneCombat.HitFlagMiss | ssFlag));
        }
        double pDef = NpcPDef(target);
        var shield = ZoneCombat.RollShield(Rng(_combatRandom, player),
            ShieldRateInArc(target, player, NpcShieldRate(target), 0),
            ps.Weapon == Fineage.Game.WeaponType.Bow);
        if (shield == ZoneCombat.ShieldResult.Perfect)
            return new SkillHitRoll(1, (byte)(ZoneCombat.HitFlagShield | ssFlag));
        if (shield == ZoneCombat.ShieldResult.Block)
            pDef += target.ShieldDef;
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

    public const int SysMsgLethalSuccess = 1668;

    /// <summary>
    /// Mobius FatalBlow / Backstab + Lethal effects for a player blow skill on a mob (<see cref="ZoneCombat.RollBlowSkill"/>:
    /// each instant effect has its own <c>calcSuccess</c>, so Lethal still rolls after a failed blow).
    /// </summary>
    SkillHitRoll RollBlow(ZoneEntity player, ZoneEntity target, SkillCombatData combat, int level, BlowEffect blow,
        PlayerCombatStats ps, bool ss)
    {
        bool front = ZoneCombat.IsInFrontOf(player.X, player.Y, target.X, target.Y, target.Heading);
        bool behind = ZoneCombat.IsBehind(player.X, player.Y, target.X, target.Y, target.Heading);
        var attrs = EffectiveAttributes(player);
        double targetEvas = (target.Kind == ZoneEntityKind.Player ? PlayerStatMods(target) : StatMods(target))
            .Apply(CombatStat.PSkillEvasion, 0d);
        var attackTraits = AttackTraitCatalog.FromAbnormals(player.Abnormals.Select(a => (a.Id, a.SkillLevel)));
        // calcBlowDamage halves the positional crit-damage bonus: criticalModPos = ((critDmgPos − 1) / 2) + 1.
        var position = ZoneCombat.PositionOf(player.X, player.Y, target.X, target.Y, target.Heading);
        var positional = SkillStatEffects.CollectPositional(_statEffects, player.Abnormals, position);
        double critDamageMod = positional.IsEmpty
            ? ps.CritDmg
            : ps.CritDmg * ZoneCombat.BlowPositionalCritDamage(positional.Apply(CombatStat.CritDmgPos, 1d));
        // Mobius calcBlowSuccess runs calcStat(BLOW_RATE, …, target, null), so a positional blow-rate func would fold
        // into ps.BlowRate here too; CT0's dagger buffs only carry positional crit rate/damage.
        var result = ZoneCombat.RollBlowSkill(Rng(_combatRandom, player), new BlowSkillInput(
            blow, combat.BlowChance, attrs.DexBonus, ps.BlowRate, front, behind, targetEvas, ps.PAtkPrecise,
            NpcPDef(target), combat.PowerAt(level), ss, ps.RandomDamage, combat.BaseCritRate, attrs.StrBonus,
            ShieldRateInArc(target, player, NpcShieldRate(target), 0), target.ShieldDef, critDamageMod,
            ZoneCombat.AttackTraitBonus(ps.Weapon, target.DefenceTraits, attackTraits), ps.CritDmgAdd,
            combat.FullLethal, combat.HalfLethal, combat.MagicLevelAt(level), target.Level, target.CurHp,
            target.NpcType is not ("RaidBoss" or "GrandBoss")));
        if (!result.Landed)
            ZoneHotPathLogs.SkillBlowFailed(combat.SkillId, front, behind);
        if (player.Session != null)
        {
            if (result.Evaded)
                ShotNotice(player.Session, SysMsgSkillDodged, $"{target.Name} dodges the attack.");
            if (result.Outcome == ZoneCombat.BlowOutcome.Critical)
                ShotNotice(player.Session, SysMsgCriticalHit, "Critical hit!");
            LethalNotice(player, result.Lethal);
        }
        int total = result.Damage + result.LethalExtra;
        // A dodged or failed blow that took no HP (no Lethal either) is a miss row: no hit reaction on the client.
        return new SkillHitRoll(total, (byte)((ss ? ZoneCombat.HitFlagSoulshot : 0)
            | (total <= 0 ? ZoneCombat.HitFlagMiss : 0)
            | (result.Outcome == ZoneCombat.BlowOutcome.Critical ? ZoneCombat.HitFlagCrit : 0)));
    }

    void LethalNotice(ZoneEntity player, ZoneCombat.LethalOutcome lethal)
    {
        if (player.Session == null)
            return;
        if (lethal == ZoneCombat.LethalOutcome.Full)
            ShotNotice(player.Session, SysMsgLethalSuccess, "Your lethal strike was successful!");
        else if (lethal == ZoneCombat.LethalOutcome.Half)
            ShotNotice(player.Session, 0, "Half-Kill!");
    }

    /// <summary>
    /// Mobius <c>Lethal</c> effect of a damage skill (Backstab, Deadly/Lethal Blow, Lethal Shot…): rolls against the
    /// target's HP after <paramref name="damage"/> and returns the extra HP to remove. Raid / grand bosses are not lethalable.
    /// </summary>
    int RollSkillLethal(ZoneEntity player, ZoneEntity target, SkillCombatData combat, int level, int damage)
    {
        if (combat.FullLethal <= 0 && combat.HalfLethal <= 0)
            return 0;
        int hpAfter = Math.Max(0, target.CurHp - damage);
        bool lethalable = target.NpcType is not ("RaidBoss" or "GrandBoss");
        var (extra, lethal) = ZoneCombat.RollLethal(Rng(_combatRandom, player), combat.FullLethal, combat.HalfLethal,
            combat.MagicLevelAt(level), target.Level, hpAfter, lethalable);
        LethalNotice(player, lethal);
        return extra;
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
}
