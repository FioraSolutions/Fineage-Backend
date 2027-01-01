using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>
    /// aCis reuse: catalog reuse when <see cref="SkillDefinition.StaticReuse"/>; otherwise
    /// base · (dReuse / mReuse / pReuse) · 333 / atkSpd. <c>calcSkillMastery</c> may snap reuse to 100 ms
    /// when reuse &gt; 10 ms (pinned L2Character cast path).
    /// </summary>
    internal int SkillReuseMsFor(ZoneEntity player, SkillDefinition template, int baseMs) =>
        SkillReuseMsFor(player, template, template.MagicType == 1, baseMs, SkillPersistRules.IsDance(template.SkillId));

    internal int SkillReuseMsFor(ZoneEntity player, SkillDefinition template, bool magic, int baseMs, bool dance = false)
    {
        var ps = PlayerStats(player);
        double mul = dance ? ps.DReuse : magic ? ps.MReuse : ps.PReuse;
        int reuse = ZoneCombat.AcisSkillReuseMs(
            baseMs, magic, template.StaticReuse, ps.MAtkSpd, ps.PAtkSpd, mul);
        if (reuse <= 10)
            return reuse;
        var attrs = EffectiveAttributes(player);
        return ZoneCombat.RollSkillMastery(
            Rng(_combatRandom, player),
            ps.SkillMastery,
            ZoneCombat.IsMageClass(player.ClassId),
            attrs.StrBonus,
            attrs.IntBonus,
            template)
            ? 100
            : reuse;
    }

    /// <summary>
    /// Mobius <c>CreatureStat.getMpConsume</c>: <c>calcStat(*MpConsumeRate, rawMp)</c> so mul/add land on the skill cost.
    /// </summary>
    internal int SkillMpCost(ZoneEntity player, SkillDefinition? template, int rawMp)
    {
        if (rawMp <= 0)
            return 0;
        if (template == null)
            return rawMp;
        var mods = PlayerStatMods(player);
        var stat = SkillPersistRules.IsDance(template.SkillId)
            ? CombatStat.DanceMpConsumeRate
            : template.MagicType == 1
                ? CombatStat.MagicalMpConsumeRate
                : CombatStat.PhysicalMpConsumeRate;
        return Math.Max(0, (int)mods.Apply(stat, rawMp));
    }

    internal void ConsumeSkillMp(ZoneEntity player, SkillDefinition template, int rawMp) =>
        player.CurMp = Math.Max(0, player.CurMp - SkillMpCost(player, template, rawMp));

    /// <summary>Mobius SysMsg 24 NOT_ENOUGH_MP.</summary>
    public const int SysMsgNotEnoughMp = 24;

    /// <summary>
    /// Mobius <c>CreatureStat.getMpInitialConsume</c>: scaled <c>mpInitialConsume</c> only (dance/stack surcharges are launch-only).
    /// </summary>
    internal int SkillMpInitialCost(ZoneEntity player, SkillDefinition template, SkillLevelData levelData) =>
        SkillMpCost(player, template, levelData.MpInitialConsume);

    /// <summary>
    /// Active songs/dances already on the bar (Mobius <c>EffectList.getDanceCount</c>, <c>isMagic == 3</c>).
    /// </summary>
    internal int ActiveSongDanceCount(ZoneEntity player)
    {
        int count = 0;
        foreach (var entry in player.Abnormals)
        {
            if (SkillPersistRules.IsDance(entry.Id))
                count++;
        }

        return count;
    }

    /// <summary>
    /// Mobius <c>CreatureStat.getMpConsume</c> at launch: base <c>mpConsume</c> plus active dance/song surcharge (never on initial).
    /// </summary>
    internal int SkillMpLaunchRaw(ZoneEntity player, SkillDefinition template, SkillLevelData levelData)
    {
        int raw = Math.Max(0, levelData.MpConsume);
        if (raw > 0 && SkillPersistRules.IsDance(template.SkillId))
        {
            int active = ActiveSongDanceCount(player);
            if (active > 0)
            {
                int nextCost = (int)Math.Ceiling(raw / 2d);
                raw += active * nextCost;
            }
        }

        return raw;
    }

    internal int SkillMpLaunchCost(ZoneEntity player, SkillDefinition template, SkillLevelData levelData) =>
        SkillMpCost(player, template, SkillMpLaunchRaw(player, template, levelData));

    /// <summary>Mobius <c>checkDoCastConditions</c> MP gate: initial + launch (with dance surcharge on launch).</summary>
    internal int SkillMpTotalPrecheck(ZoneEntity player, SkillDefinition template, SkillLevelData levelData) =>
        SkillMpInitialCost(player, template, levelData) + SkillMpLaunchCost(player, template, levelData);

    /// <summary>
    /// Mobius <c>Creature.reduceHp(value, this, awake, dot=false, isHPConsumption=true)</c>: the flat <c>hpConsume</c>
    /// comes off the caster with the normal HP floor. <c>checkDoCastConditions</c> has already required
    /// <c>CurHp &gt; hpConsume</c>, so a paid cast lands on at least 1 HP and never kills.
    /// Body To Mind 1157, Sacrifice 69, Touch of Life 341, Zealot 420, Shade Sacrifice 4707 all pay here.
    /// </summary>
    internal bool ConsumeSkillHp(ZoneEntity player, int hpConsume)
    {
        if (hpConsume <= 0)
            return false;
        // Mobius reduceHp(..., isHPConsumption=true): a cost paid by the caster, not incoming damage —
        // no CP, no shield, no death, so it must not run through the target-damage path.
        player.CurHp = Math.Max(0, player.CurHp - hpConsume); // hp-write: skill HP cost (Mobius reduceHp isHPConsumption)
        return true;
    }

    /// <summary>
    /// Mobius <c>beginCast</c> initial MP only. Launch <c>mpConsume</c> is paid at hit time
    /// (<see cref="TryPaySkillLaunchMpAtHit"/>). HP cost is also at hit. Sets <c>SkillCastChargeLaunchMp</c> when this
    /// cast entered the normal skill economy; item / 0-mp scroll paths leave it false.
    /// </summary>
    /// <returns>The caster's MP bar to hand to <see cref="FanoutSkill"/>, or null when initial MP is zero.</returns>
    internal StatusUpdateMsg? PaySkillCost(ZoneEntity player, SkillDefinition template, SkillLevelData levelData)
    {
        player.SkillCastChargeLaunchMp = true;
        int initial = SkillMpInitialCost(player, template, levelData);
        if (initial <= 0)
            return null;
        ConsumeSkillMp(player, template, levelData.MpInitialConsume);
        return CasterMpStatus(player);
    }

    /// <summary>
    /// Mobius <c>onMagicHitTimer</c>: pay launch MP or abort the cast with SysMsg 24, skipping HP cost and skill effect.
    /// </summary>
    /// <returns><see langword="true"/> when launch MP was paid or not required.</returns>
    internal bool TryPaySkillLaunchMpAtHit(ZoneEntity player, SkillDefinition template, SkillLevelData levelData,
        bool fanoutStatus = true)
    {
        int cost = SkillMpLaunchCost(player, template, levelData);
        if (cost <= 0)
            return true;
        if (player.CurMp < cost)
        {
            if (player.Session is { } session)
                ShotNotice(session, SysMsgNotEnoughMp, "Not enough MP.");
            AbortCast(player, "no-mp", notify: false);
            return false;
        }

        ConsumeSkillMp(player, template, SkillMpLaunchRaw(player, template, levelData));
        if (fanoutStatus && NetBridge != null)
            NetBridge.FanoutStatusUpdate([player.ObjectId], CasterMpStatus(player));
        return true;
    }

    /// <summary>
    /// Mobius <c>onMagicHitTimer</c> → <c>_status.reduceHp(consumeHp, this, true)</c> with
    /// <c>isHPConsumption = true</c>: the caster's own skill price, paid next to the skill effect. It is not incoming
    /// damage — no CP, no shield, no death, no hurt presentation on the client (<see cref="StatusUpdateMsg.HpIsSkillCost"/>).
    /// </summary>
    /// <returns>The caster's HP/MP bars, or null when the skill has no HP price at this level.</returns>
    internal StatusUpdateMsg? PaySkillHpCost(ZoneEntity player, int hpConsume)
    {
        if (!ConsumeSkillHp(player, hpConsume))
            return null;
        StatusUpdateMsg vitals = CasterVitalsStatus(player);
        vitals.HpIsSkillCost = true;
        return vitals;
    }

    /// <summary>The caster's two bars after a cast that moved HP and MP (MP alone has <see cref="CasterMpStatus"/>).</summary>
    internal static StatusUpdateMsg CasterVitalsStatus(ZoneEntity player) => new()
    {
        ObjectId = player.ObjectId,
        WireGeneration = RequireWireGeneration(player),
        AttributeIds = [InterludeStatus.CurHp, InterludeStatus.MaxHp, InterludeStatus.CurMp, InterludeStatus.MaxMp],
        Values = [player.CurHp, player.MaxHp, player.CurMp, player.MaxMp]
    };
    /// <summary>Zero the shield rate when the attacker is outside the Mobius shield cone.</summary>
    internal double ShieldRateInArc(ZoneEntity defender, ZoneEntity attacker, double rate, int shieldDefAngleBonus)
    {
        if (rate <= 1e-6)
            return 0;
        return ZoneCombat.ShieldArcCovers(
            defender.X, defender.Y, defender.Heading, attacker.X, attacker.Y, shieldDefAngleBonus)
            ? rate
            : 0;
    }

    /// <summary>
    /// Mobius reflectDam / absorbDam after a hit lands. Reflect is not itself reflected. Bows skip both.
    /// </summary>
    internal void ApplyReflectAndAbsorb(ZoneEntity attacker, ZoneEntity target, int damage)
    {
        if (damage <= 0 || attacker.ObjectId == target.ObjectId)
            return;
        bool bow = attacker.Kind == ZoneEntityKind.Player &&
                   PlayerStats(attacker).Weapon == WeaponType.Bow;

        double reflectPct = target.Kind == ZoneEntityKind.Player
            ? PlayerStats(target).ReflectDam
            : StatMods(target).Apply(CombatStat.ReflectDam, 0d);
        int reflected = ZoneCombat.ReflectedDamage(damage, reflectPct, target.MaxHp, bow);
        if (reflected > 0 && attacker.CurHp > 0)
        {
            ApplyTargetDamage(attacker, target, reflected);
            if (attacker.Kind == ZoneEntityKind.Player)
                FanoutVitals(attacker, PlayerVitalsStatus(attacker));
            else
                FanoutVitals(attacker, StatusFor(attacker));
            if (attacker.CurHp <= 0)
                KillFromReflect(attacker, target);
        }

        if (bow || attacker.Kind != ZoneEntityKind.Player || attacker.CurHp <= 0)
            return;
        var aps = PlayerStats(attacker);
        int absorb = ZoneCombat.AbsorbedDamage(damage, aps.AbsorbDam, attacker.MaxHp - attacker.CurHp, bow);
        if (absorb <= 0)
            return;
        attacker.CurHp = Math.Min(attacker.MaxHp, attacker.CurHp + absorb);
        FanoutVitals(attacker, PlayerVitalsStatus(attacker));
    }

    void KillFromReflect(ZoneEntity attacker, ZoneEntity target)
    {
        if (attacker.Kind == ZoneEntityKind.Player)
        {
            ApplyPlayerDeath(attacker, target.ObjectId);
        }
        else if (attacker.Kind == ZoneEntityKind.Npc && attacker.Summon == null)
        {
            RemoveDeadNpc(attacker, killer: target.Kind == ZoneEntityKind.Player ? target : CreditOf(target));
        }
    }

    internal int HealedAmount(ZoneEntity target, int rawHeal)
    {
        if (rawHeal <= 0)
            return 0;
        var mods = target.Kind == ZoneEntityKind.Player
            ? PlayerStatMods(target)
            : StatMods(target);
        return Math.Max(0, (int)mods.Apply(CombatStat.HealEffect, rawHeal));
    }

    internal NpcRaceStatMods PlayerNpcRaceStatMods(ZoneEntity player, bool? nightOverride = null)
    {
        bool isNight = nightOverride ?? IsNight;
        var gate = StatFoldGateContext.For(player, isNight);
        NpcRaceStatMods? mods = null;
        var passiveLevels = ActivePassiveLevels(player);
        if (passiveLevels.Count > 0)
        {
            mods = _passives.CollectNpcRacePassives(
                passiveLevels,
                kinds => ConditionUsingItemType.Matches(player.Inventory, kinds),
                mods,
                resting: gate.Resting,
                hpPercent: gate.HpPercent,
                moving: gate.Moving,
                running: gate.Running,
                isNight: gate.Night,
                wearingSlot: slots => ConditionUsingItemType.MatchesSlot(player.Inventory, slots));
        }

        if (player.Abnormals.Count > 0)
        {
            mods = SkillStatEffects.CollectNpcRace(
                _statEffects,
                player.Abnormals,
                kinds => ConditionUsingItemType.Matches(player.Inventory, kinds),
                slots => ConditionUsingItemType.MatchesSlot(player.Inventory, slots),
                gate.HpPercent,
                mods);
        }

        return mods ?? NpcRaceStatMods.None;
    }

    internal NpcRaceStatMods EntityNpcRaceStatMods(ZoneEntity entity)
    {
        if (entity.Kind == ZoneEntityKind.Player)
            return PlayerNpcRaceStatMods(entity);
        if (entity.Abnormals.Count == 0)
            return NpcRaceStatMods.None;
        return SkillStatEffects.CollectNpcRace(_statEffects, entity.Abnormals, mods: null) ?? NpcRaceStatMods.None;
    }

    /// <summary>aCis <c>Formulas.calcPhysDam</c> NPC creature-type multiplier (skipped when target is not an NPC).</summary>
    internal int ApplyNpcRacePhysDamageMult(ZoneEntity attacker, ZoneEntity target, int damage)
    {
        if (damage <= 0 || target.Kind != ZoneEntityKind.Npc)
            return damage;
        string race = string.IsNullOrEmpty(target.CreatureRace) ? NpcRaceOf(target) : target.CreatureRace;
        var atkMods = attacker.Kind == ZoneEntityKind.Player
            ? PlayerNpcRaceStatMods(attacker)
            : EntityNpcRaceStatMods(attacker);
        var defMods = EntityNpcRaceStatMods(target);
        double mult = NpcRaceStatCatalog.PhysDamageMultiplier(true, race, atkMods, defMods);
        if (mult <= 0)
            return 0;
        if (Math.Abs(mult - 1d) < 1e-9)
            return damage;
        return Math.Max(1, (int)(damage * mult));
    }
}
