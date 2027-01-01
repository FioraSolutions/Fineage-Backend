using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius instant effect classes (GetAgro, TargetMe, HpDrain, HpByLevel, CpDamPercent, Lethal, RunAway,
/// PolearmSingleTarget, ConsumeBody). Classification is by effect name, never by skill id.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>SystemMessageId.S1_HP_HAS_BEEN_RESTORED</c> (322).</summary>
    public const int SysMsgHpRestored = 322;

    static bool EffectNameIs(SkillEffectCatalog.Effect effect, string name) =>
        effect.Name.Equals(name, StringComparison.OrdinalIgnoreCase);

    static bool RowsHave(SkillEffectCatalog.Effect[] rows, string name)
    {
        foreach (var row in rows)
        {
            if (EffectNameIs(row, name))
                return true;
        }
        return false;
    }

    /// <summary>
    /// Instant hostile payloads that must not fall through to <c>skill-combat.json</c> damage:
    /// GetAgro / TargetMe, CpDamPercent, Lethal, RunAway.
    /// </summary>
    static bool HasHostileInstantPayload(SkillEffectCatalog.Effect[] rows) =>
        RowsHave(rows, "GetAgro") || RowsHave(rows, "TargetMe") ||
        RowsHave(rows, "CpDamPercent") || RowsHave(rows, "Lethal") || RowsHave(rows, "RunAway");

    /// <summary>Mobius Life Scavenge family: <c>HpByLevel</c> on a <c>CORPSE_MOB</c> plus <c>ConsumeBody</c>.</summary>
    static bool HasCorpseScavengePayload(SkillEffectCatalog.Effect[] rows) =>
        RowsHave(rows, "HpByLevel");

    internal bool HasPolearmSingleTarget(ZoneEntity player)
    {
        foreach (var ab in player.Abnormals)
        {
            if (_skillEffects.TryGet(ab.Id, out var rows) && RowsHave(rows, "PolearmSingleTarget"))
                return true;
        }
        return false;
    }

    bool EffectChanceFails(ZoneEntity caster, SkillEffectCatalog.Effect effect)
    {
        int chance = effect.Chance;
        // Missing chance (0) means Mobius default 100 — the roll is skipped.
        if (chance <= 0 || chance >= 100)
            return false;
        return Rng(_combatRandom, caster).Next(100) >= chance;
    }

    static bool IsAuraTarget(SkillDefinition template) =>
        template.TargetType.Equals("AURA", StringComparison.OrdinalIgnoreCase);

    static bool IsFrontAuraTarget(SkillDefinition template) =>
        template.TargetType.Equals("FRONT_AURA", StringComparison.OrdinalIgnoreCase);

    static bool IsFrontAreaTarget(SkillDefinition template) =>
        template.TargetType.Equals("FRONT_AREA", StringComparison.OrdinalIgnoreCase);

    static bool IsAreaTarget(SkillDefinition template) =>
        template.TargetType.Equals("AREA", StringComparison.OrdinalIgnoreCase);

    static bool IsAreaCorpseMobTarget(SkillDefinition template) =>
        SkillDefinition.IsAreaCorpseMobTarget(template.TargetType);

    /// <summary>Mobius <c>FrontArea</c> / <c>FrontAura</c>: arc filter relative to caster heading.</summary>
    static bool RequiresFrontArcFilter(SkillDefinition template) =>
        IsFrontAreaTarget(template) || IsFrontAuraTarget(template);

    static bool IsMultiHostileTarget(SkillDefinition template) =>
        IsAuraTarget(template) || IsFrontAuraTarget(template) || IsFrontAreaTarget(template) ||
        IsAreaTarget(template) || IsAreaCorpseMobTarget(template);

    /// <summary>
    /// Party, peace, PvP colour, non-combat NPCs, and summons (via their owner) for hostile AoE / pole splash.
    /// </summary>
    bool RefusedHostileSkillVictim(ZoneEntity caster, ZoneEntity entity, ZoneEntity? primary)
    {
        if (primary != null && entity.ObjectId == primary.ObjectId)
            return false;

        if (entity.Kind == ZoneEntityKind.Npc)
        {
            if (entity.Summon != null)
            {
                if (OwnerOf(entity) is not { } owner)
                    return true;
                if (ReferenceEquals(CreditOf(caster), owner))
                    return true;
                if (SameParty(caster.ObjectId, owner.ObjectId))
                    return true;
                if (!PlayerAutoAttackable(caster, owner))
                    return true;
                if (caster.Session != null &&
                    PeacePlayableRefused(caster.Session, caster, owner, notify: false))
                    return true;
                return false;
            }

            if (entity.SiegeNpc != null)
                return false;

            if (!ZoneCombat.TakesNpcCombatDamage(entity.NpcType, entity.Attackable))
                return true;
            return false;
        }

        if (entity.Kind == ZoneEntityKind.Player)
        {
            if (!PlayerAutoAttackable(caster, entity))
                return true;
            if (caster.Session != null &&
                PeacePlayableRefused(caster.Session, caster, entity, notify: false))
                return true;
            return false;
        }

        return true;
    }

    /// <summary>
    /// Mobius AURA / FRONT_AURA (around the caster), AREA and FRONT_AREA (around the primary when <c>castRange ≥ 0</c>;
    /// front arc for FRONT_AREA is still relative to the caster, <c>FrontArea.java</c>).
    /// </summary>
    /// <remarks>
    /// Candidates come from the caster's AOI neighbourhood, which is exactly the set this used to keep: the old body
    /// walked <c>_byId.Values</c> and then dropped every entity outside <c>_aoi.GetVisible(caster)</c>, so the whole-world
    /// scan only threw away 34k entities per cast (~19 ms p99 in <c>commands.apply</c> with one bot in the full world).
    /// Mobius does the same: the <c>Aura</c> / <c>Area</c> target handlers read <c>World.getVisibleObjectsInRange</c>,
    /// the caster's surrounding <c>WorldRegion</c>s. Ids stay in ascending object-id order, Mobius' iteration order.
    /// </remarks>
    List<ZoneEntity> HostileAffectTargets(ZoneEntity caster, ZoneEntity? primary, SkillDefinition template, int skillLevel)
    {
        int range = ResolveAffectRange(template, skillLevel);
        int cx, cy;
        if (IsAuraTarget(template) || IsFrontAuraTarget(template))
        {
            cx = caster.X;
            cy = caster.Y;
        }
        else if (primary != null)
        {
            cx = primary.X;
            cy = primary.Y;
        }
        else
            return [];

        var candidates = t_affectCandidates ??= [];
        candidates.Clear();
        _aoi.CollectVisible(caster.ObjectId, candidates);
        candidates.Sort();

        var targets = new List<ZoneEntity>(candidates.Count);
        foreach (int id in candidates)
        {
            // The AOI can still list an id the world already dropped: leave is deferred to the region commit.
            if (!_byId.TryGetValue(id, out var entity))
                continue;
            if (entity.Dead || entity.CurHp <= 0)
                continue;
            if (ReferenceEquals(entity, caster))
                continue;
            if (!IsAttackable(caster, entity))
                continue;
            if (RefusedHostileSkillVictim(caster, entity, primary))
                continue;
            if (!ZoneCombat.InCastRange(cx, cy, entity.X, entity.Y, range))
                continue;
            // VisibleTo also required SameInstance; AOI cells are not instance-scoped, so that check stays here.
            if (entity.InstanceId != caster.InstanceId)
                continue;
            bool isFrontAreaPrimary = IsFrontAreaTarget(template) &&
                                      primary != null && entity.ObjectId == primary.ObjectId;
            if (RequiresFrontArcFilter(template) && !isFrontAreaPrimary &&
                !ZoneCombat.IsInFrontOf(entity.X, entity.Y, caster.X, caster.Y, caster.Heading))
                continue;
            targets.Add(entity);
        }

        return targets;
    }

    [ThreadStatic] static List<int>? t_affectCandidates;

    /// <summary>Test/diagnostics: the object ids <see cref="HostileAffectTargets"/> picks, in order.</summary>
    internal List<int> HostileAffectTargetIds(ZoneEntity caster, ZoneEntity? primary, int skillId)
    {
        var template = _game.Skills.Find(skillId)
            ?? throw new InvalidOperationException($"skill {skillId} is not in the catalog");
        int level = 1;
        if (caster.KnownSkills.TryGetValue(skillId, out var known) && known > 0)
            level = known;
        return HostileAffectTargets(caster, primary, template, level).ConvertAll(static e => e.ObjectId);
    }

    /// <summary>Test hook: puts an entity into the AOI, which a spawn does through <c>MaterializeSpawn</c>.</summary>
    internal void EnterAoi(int objectId, int x, int y)
    {
        using (_affinity.Step())
            _aoi.Enter(objectId, x, y);
    }

    /// <summary>
    /// Apply abnormals (when the skill has one), effectPoint hate, and instant payloads to every affect target.
    /// </summary>
    void ApplyHostileAffect(
        ZoneEntity caster, ZoneEntity? primary, SkillDefinition template, SkillLevelData levelData, int level, long now)
    {
        if (primary != null && (primary.Dead || primary.CurHp <= 0) && !IsMultiHostileTarget(template))
            return;
        int effectPoint = template.EffectPointAt(level);
        var targets = IsMultiHostileTarget(template)
            ? HostileAffectTargets(caster, primary, template, level).ToList()
            : (primary != null ? new List<ZoneEntity> { primary } : new List<ZoneEntity>());
        foreach (var t in targets)
        {
            FlagHostileSkillPvP(caster, t, now);
            var victim = ResolveHostileAffectVictim(
                caster, t, template, Rng(_combatRandom, caster), out ZoneCombat.AcisSkillReflect reflect);
            if (template.AppliesAbnormal)
            {
                bool reflected = !ReferenceEquals(victim, t);
                if (ApplyAbnormalFromSkill(template, levelData, victim, now, attacker: caster))
                {
                    if (reflected)
                        NotifyReflectedSkillEffect(caster, template);
                }
            }
            if (t.Kind == ZoneEntityKind.Npc)
                ApplyEffectPointHate(caster, t, effectPoint, template, template.SkillId);
            if (IsTurnPassive(template.AbnormalType))
                PacifyNpc(t, caster, now);
            RunInstantPayloadEffects(caster, victim, template.SkillId, level, now);
            if (template.AcisSkillType is "WARRIOR_BANE" or "MAGE_BANE")
                RunDispelBySlotProbabilityOnLand(victim, template.SkillId, level, caster);
        }
    }

    /// <summary>
    /// Mobius GetAgro: chance-gated, set attack intention on an attackable; clan-mates in <c>clanHelpRange</c>
    /// gain 200 hate. Optional <c>affectPlayers</c> starts auto-attack on the victim (and nearby enemies in <c>range</c>).
    /// </summary>
    internal void ApplyGetAgro(ZoneEntity caster, ZoneEntity target, SkillEffectCatalog.Effect effect, long now)
    {
        if (EffectChanceFails(caster, effect))
            return;
        if (target.Kind == ZoneEntityKind.Npc && target.Attackable)
        {
            if (target.CurHp <= 0)
                return;
            AddHate(target, caster, hate: 1);
            if (target.Running == false)
            {
                target.Running = true;
                FanoutMoveType(target);
            }
            CallGetAgroClanAssist(target, caster, now);
            return;
        }

        bool affectPlayers = effect.ReadExtra("affectPlayers").Equals("true", StringComparison.OrdinalIgnoreCase);
        if (!affectPlayers || target.Kind != ZoneEntityKind.Player)
            return;
        StartAutoAttackOn(target, caster);
        int range = effect.ReadExtraInt("range");
        if (range <= 0 || caster.Kind != ZoneEntityKind.Player)
            return;
        foreach (var nearby in Players())
        {
            if (nearby.ObjectId == caster.ObjectId || nearby.ObjectId == target.ObjectId || nearby.Dead)
                continue;
            if (!ZoneCombat.InCastRange(target.X, target.Y, nearby.X, nearby.Y, range))
                continue;
            if (!IsAttackable(caster, nearby) || !PlayerAutoAttackable(nearby, caster))
                continue;
            // Same party / clan do not turn on the caster (Mobius GetAgro).
            if (SamePartyOrClan(nearby, caster))
                continue;
            StartAutoAttackOn(nearby, caster);
        }
    }

    void CallGetAgroClanAssist(ZoneEntity targetNpc, ZoneEntity caster, long now)
    {
        if (targetNpc.Clans == null || targetNpc.ClanHelpRange <= 0)
            return;
        foreach (int id in _aoi.GetVisible(targetNpc.ObjectId))
        {
            if (!_byId.TryGetValue(id, out var other))
                continue;
            if (other.Kind != ZoneEntityKind.Npc || ReferenceEquals(other, targetNpc) || other.CurHp <= 0 ||
                !other.Attackable || other.Clans == null || !other.Clans.Any(c => targetNpc.Clans.Contains(c)) ||
                !ZoneCombat.Within(targetNpc.X, targetNpc.Y, other.X, other.Y, targetNpc.ClanHelpRange) ||
                !SameInstance(targetNpc.ObjectId, other.ObjectId))
                continue;
            AddHate(other, caster, hate: 200);
            if (!other.Running)
            {
                other.Running = true;
                FanoutMoveType(other);
            }
        }
    }

    /// <summary>Mobius TargetMe: lock an attackable (or playable, when PvP allows) onto the caster.</summary>
    internal void ApplyTargetMe(ZoneEntity caster, ZoneEntity target, SkillEffectCatalog.Effect effect)
    {
        if (EffectChanceFails(caster, effect))
            return;
        if (target.Kind == ZoneEntityKind.Npc && target.Attackable && target.CurHp > 0)
        {
            AddHate(target, caster, hate: 1);
            return;
        }
        if (target.Kind == ZoneEntityKind.Player)
            StartAutoAttackOn(target, caster);
    }

    void StartAutoAttackOn(ZoneEntity attacker, ZoneEntity victim)
    {
        if (attacker.Session is not { } session || victim.Dead)
            return;
        SetPlayerCombatTarget(session, attacker, victim);
        attacker.Intent.AutoAttackForced = true;
        attacker.Intent.AutoAttackTargetId = victim.ObjectId;
    }

    bool SamePartyOrClan(ZoneEntity a, ZoneEntity b) =>
        SameParty(a.ObjectId, b.ObjectId) || (a.ClanId != 0 && a.ClanId == b.ClanId);

    /// <summary>Mobius CpDamPercent: <c>(currentCp · power) / 100</c>, players only. Wakes Fake Death.</summary>
    internal void ApplyCpDamPercent(ZoneEntity caster, ZoneEntity target, SkillEffectCatalog.Effect effect, int level)
    {
        if (target.Kind != ZoneEntityKind.Player)
            return;
        if (target.FakeDeath)
            WakeUpFromFakeDeath(target, "damage");
        double power = effect.PowerAt(level);
        int damage = (int)(target.CurCp * power / 100d);
        if (damage <= 0)
            return;
        ReduceCp(target, damage);
        FanoutVitals(target, PlayerVitalsStatus(target));
        MaybeBreakCast(target, damage);
    }

    /// <summary>
    /// Mobius <c>Lethal.onStart</c> for a skill whose Lethal is an instant payload (no damage formula rolls it). The
    /// roll is <see cref="RollLethalFor"/> — the same one the blow and damage-skill paths use — and what it does to
    /// the victim is decided once, by <see cref="ApplyLethalOutcome"/>.
    /// </summary>
    internal void ApplyLethalEffect(ZoneEntity caster, ZoneEntity target, SkillEffectCatalog.Effect effect, SkillDefinition? template, int level)
    {
        int full = effect.ReadExtraInt("fullLethal");
        int half = effect.ReadExtraInt("halfLethal");
        int magicLevel = 0;
        if (template != null && template.TryLevelData(level, out var ld))
            magicLevel = ld.MagicLevel;
        // Both gates (no Lethal row, dead victim) live in RollLethalFor / ApplyLethalOutcome, so this site cannot
        // drift from the blow and damage-skill paths.
        ApplyLethalOutcome(target, RollLethalFor(caster, target, full, half, magicLevel, Math.Max(0, target.CurHp)));
    }

    /// <summary>Mobius RunAway: attackable only, <c>Rnd(100) &gt; power</c> fails, then fear for <c>time</c> seconds.</summary>
    internal void ApplyRunAway(ZoneEntity caster, ZoneEntity target, SkillEffectCatalog.Effect effect, int skillId, long now)
    {
        if (target.Kind != ZoneEntityKind.Npc || !target.Attackable || target.Dead)
            return;
        int power = (int)effect.Power;
        if (power > 0 && Rng(_combatRandom, caster).Next(100) > power)
            return;
        MaybeBreakCast(target, 1);
        int timeSec = effect.ReadExtraInt("time");
        if (timeSec <= 0)
            timeSec = 20;
        StartFearFlee(target, caster, alongHeading: false);
        long until = now + timeSec * 1000L;
        target.Abnormals.RemoveAll(a => a.Slot.Equals("TURN_FLEE", StringComparison.OrdinalIgnoreCase));
        target.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = skillId,
            Value = 1,
            SkillLevel = 1,
            Slot = "TURN_FLEE",
            ExpiresAtUnixMs = until
        });
        _byId.Join(target, ActiveSets.WithAbnormals);
        FanoutAbnormal(target);
    }

    /// <summary>Mobius HpByLevel: heal the effector by the effect power (Life Scavenge <c>#drain</c> table).</summary>
    internal void ApplyHpByLevel(ZoneEntity caster, SkillEffectCatalog.Effect effect, int level)
    {
        int abs = (int)effect.PowerAt(level);
        if (abs <= 0 || caster.MaxHp <= 0)
            return;
        int before = caster.CurHp;
        caster.CurHp = Math.Min(caster.MaxHp, caster.CurHp + abs);
        int restored = caster.CurHp - before;
        if (restored <= 0)
            return;
        if (caster.Kind == ZoneEntityKind.Player)
            FanoutVitals(caster, PlayerVitalsStatus(caster));
        else
            FanoutVitals(caster, StatusFor(caster));
        if (caster.Session != null)
            ShotNotice(caster.Session, SysMsgHpRestored, $"{restored} HP has been restored.");
    }

    /// <summary>
    /// aCis <c>L2SkillDrain</c> (ref/acis-382-stable/L2SkillDrain.java): restore HP from <c>absorbPart</c> /
    /// <c>absorbAbs</c> using rolled magic damage and target vitals <b>before</b> <c>reduceCurrentHp</c>.
    /// </summary>
    internal void ApplyAcisDrainHeal(
        ZoneEntity caster,
        ZoneEntity target,
        int rolledDamage,
        int skillId,
        int skillLevel)
    {
        if (rolledDamage <= 0 || caster.Dead)
            return;
        if (_game.Skills.Find(skillId) is not { IsAcisDrain: true } template)
            return;
        if (!template.TryLevelData(skillLevel, out var levelData) || !levelData.AbsorbPart.HasValue)
        {
            ZoneHotPathLogs.SkillCombatMissing(skillId);
            return;
        }

        bool targetPlayable = target.Kind == ZoneEntityKind.Player && target.Session != null
                              || target.Kind == ZoneEntityKind.Npc && target.Summon != null;
        int drainBase = AcisSkillDrain.DrainBase(rolledDamage, targetPlayable, target.CurCp, target.CurHp);
        double hpAdd = AcisSkillDrain.HpAdd(drainBase, levelData.AbsorbPart.Value, levelData.AbsorbAbs);
        if (hpAdd <= 0)
            return;
        int room = Math.Max(0, caster.MaxHp - caster.CurHp);
        int restore = (int)Math.Min(room, Math.Floor(hpAdd));
        if (restore <= 0)
            return;
        caster.CurHp += restore;
        if (caster.Kind == ZoneEntityKind.Player)
            FanoutVitals(caster, PlayerVitalsStatus(caster));
        else
            FanoutVitals(caster, StatusFor(caster));
    }

    /// <summary>
    /// Life Scavenge: corpse-mob target, heal the caster from <c>HpByLevel</c>, then <c>ConsumeBody</c>.
    /// </summary>
    string? TrySkillUseLifeScavenge(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now)
    {
        int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
        {
            IncorrectTarget(session);
            return null;
        }
        if (!TryValidateMobCorpseForSkill(session, player, target, template, request.SkillId, sweep: false,
                requireDrainWindow: true, request.PendingTargetWireGeneration, out var corpseError))
            return corpseError;
        if (!TryEnsureSingleCorpseCastRange(session, player, target, request, template, now, out var rangeError))
            return rangeError;
        if (ConsumeItemBlocked(session, player, levelData))
            return null;

        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;

        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        SetPlayerCombatTarget(session, player, target);

        int corpseId = target.ObjectId;
        uint corpseWire = RequireWireGeneration(target);
        ScheduleEffect(player, target, template, level, now, hitMs, (t, at) =>
        {
            if (t.ObjectId != corpseId || !_byId.ContainsKey(corpseId)
                || RequireWireGeneration(t) != corpseWire || !IsNpcCorpse(t, at))
                return;
            if (_skillEffects.TryGet(request.SkillId, out var rows))
            {
                foreach (var effect in rows)
                {
                    if (EffectNameIs(effect, "HpByLevel"))
                        ApplyHpByLevel(player, effect, level);
                    else if (EffectNameIs(effect, "ConsumeBody") && t.Kind == ZoneEntityKind.Npc)
                        DespawnNpc(t);
                }
            }
        }, allowDeadTarget: true);
        return null;
    }
    /// <summary>True aura types: no primary target required (Mobius <c>Aura</c> / <c>FrontAura</c> handlers).</summary>
    bool IsSelfCenteredHostile(SkillDefinition template) =>
        IsAuraTarget(template) || IsFrontAuraTarget(template);

    /// <summary>
    /// Shared target/refusal gates for debuffs and hostile utilities. Only AURA / FRONT_AURA are self-centred;
    /// AREA / FRONT_AREA with <c>castRange ≥ 0</c> require an attackable primary (Mobius <c>Area</c> / <c>FrontArea</c>).
    /// </summary>
    bool TryResolveHostileSkillTarget(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        long now,
        out ZoneEntity? target,
        out string? error)
    {
        target = null;
        error = null;
        if (SkillDefinition.IsAreaCorpseMobTarget(template.TargetType))
            return TryResolveAreaCorpseMobHostileTarget(session, player, request, template, now, out target, out error);
        int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        bool selfCentered = IsSelfCenteredHostile(template);
        if (targetId <= 0)
        {
            if (selfCentered)
                return true;
            error = SkillProtocol.Target;
            return false;
        }
        if (!_byId.TryGetValue(targetId, out var picked) ||
            !IsAttackable(player, picked) ||
            !VisibleTo(player.ObjectId, targetId))
        {
            if (selfCentered)
                return true;
            error = SkillProtocol.Target;
            return false;
        }
        if (!request.CtrlPressed && NeedsForce(player, picked))
            return selfCentered; // aura proceeds without that primary; a single-target skill is silently refused
        if (HostilePlayableRefused(session, player, picked, badSkill: true) ||
            SiegeFriendRefused(session, player, picked) ||
            PeacePlayableRefused(session, player, picked))
            return selfCentered;
        if (selfCentered)
        {
            if (InSkillCastRange(player, picked, template.CastRange))
                target = picked;
            return true;
        }
        if (!TryEnsureHostileSkillRange(session, player, picked, request, template, now, out var rangeError))
        {
            error = rangeError;
            return false;
        }
        target = picked;
        return true;
    }

    /// <summary>MP, item consume, animation, reuse, and the hit-timer callback for a hostile skill.</summary>
    string? LaunchHostileSkill(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        SkillDefinition template,
        SkillLevelData levelData,
        int level,
        long now,
        ZoneEntity? target)
    {
        if (ConsumeItemBlocked(session, player, levelData))
            return null;
        if (target != null)
            UpdatePvPStatus(player, target, now);
        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;
        var anim = target ?? player;
        var cast = BuildCast(player, anim, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, anim, now);
        FanoutSkill(player, anim, cast, targetStatus: null, casterStatus);
        EnterCombatStanceOnCast(player, template, level, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        if (target != null)
            SetPlayerCombatTarget(session, player, target);
        ScheduleEffect(player, anim, template, level, now, hitMs, (_, at) =>
        {
            ApplyHostileAffect(player, target, template, levelData, level, at);
        });
        return null;
    }

    /// <summary>
    /// [agent 1] Mobius <c>doAttackHitByPole</c>: up to <c>AtkCountMax - 1</c> extra targets in melee reach,
    /// skipped while <c>PolearmSingleTarget</c> (Focus Attack) is on the bar. Candidates come from the attacker's
    /// visible set in ascending object id. The caller decides soulshot discharge from these rolls (a splash hit
    /// counts as hitted, Creature.java:1456-1517 / 1218-1226) and queues them after <c>StartSwing</c>.
    /// </summary>
    List<PendingMeleeHit> CollectPoleSplashHits(ZoneEntity player, ZoneEntity primary, PlayerCombatStats ps, bool soulshot, long due)
    {
        var hits = new List<PendingMeleeHit>();
        if (ps.Weapon != WeaponType.Pole || HasPolearmSingleTarget(player))
            return hits;
        int extra = Math.Max(0, ps.AtkCountMax - 1);
        if (extra <= 0)
            return hits;
        var visible = t_splashCandidates ??= [];
        visible.Clear();
        _aoi.CollectVisible(player.ObjectId, visible);
        visible.Sort();
        int attackerRadius = CollisionRadiusOf(player);
        int attackArc = ps.PowerAttackAngle;
        int queued = 0;
        double splashDamagePercent = 85d;
        foreach (int id in visible)
        {
            if (queued >= extra)
            {
                if (CombatTrace.Enabled)
                    TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity: null, "splash_cap");
                break;
            }

            if (!_byId.TryGetValue(id, out var entity))
            {
                if (CombatTrace.Enabled)
                    TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity: null, "unknown_id");
                continue;
            }

            if (ReferenceEquals(entity, primary) || ReferenceEquals(entity, player))
                continue;
            if (entity.Dead || entity.CurHp <= 0)
            {
                TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity, "dead");
                continue;
            }

            if (!SameInstance(player.ObjectId, entity.ObjectId))
            {
                TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity, "instance");
                continue;
            }

            if (!IsAttackable(player, entity))
            {
                TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity, "not_attackable");
                continue;
            }

            if (RefusedHostileSkillVictim(player, entity, primary: primary))
            {
                TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity, "refused_victim");
                continue;
            }

            int reach = ZoneCombat.AttackReach(ps.AttackRange, attackerRadius, CollisionRadiusOf(entity));
            int dist = ZoneCombat.DistanceXy(player.X, player.Y, entity.X, entity.Y);
            if (!ZoneCombat.Within(player.X, player.Y, entity.X, entity.Y, reach))
            {
                TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity, "out_of_reach", dist, reach);
                continue;
            }

            if (Math.Abs(entity.Z - player.Z) > 650)
            {
                TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity, "z_delta");
                continue;
            }

            double bearing = ZoneCombat.AngleFrom(player.X, player.Y, entity.X, entity.Y);
            double angleDiff = ZoneCombat.FacingAngleDiffDegrees(player.X, player.Y, entity.X, entity.Y, player.Heading);
            if (!ZoneCombat.IsFacing(player.X, player.Y, entity.X, entity.Y, player.Heading, attackArc))
            {
                TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity, "out_of_arc",
                    dist, reach, bearing, angleDiff, attackArc);
                continue;
            }

            var (damage, flags) = RollPlayerMelee(player, ps, entity, soulshot, splashDamagePercent);
            hits.Add(new PendingMeleeHit(player.ObjectId, entity.ObjectId, damage, due, flags, AttackerLine: true));
            queued++;
            splashDamagePercent /= 1.15d;
            TracePoleSplashCandidate(player, primary, ps, extra, queued, id, entity, "hit",
                dist, reach, bearing, angleDiff, attackArc);
        }

        return hits;
    }

    void TracePoleSplashCandidate(
        ZoneEntity player, ZoneEntity primary, PlayerCombatStats ps, int splashCap, int queued,
        int candidateId, ZoneEntity? entity, string reason, int dist = -1, int reach = -1,
        double bearingDeg = double.NaN, double angleDiffDeg = double.NaN, int attackArc = 0)
    {
        if (!CombatTrace.Enabled)
            return;
        int ex = entity?.X ?? 0;
        int ey = entity?.Y ?? 0;
        bool coLocatedPlayer = entity != null && entity.X == player.X && entity.Y == player.Y;
        bool coLocatedPrimary = entity != null && entity.X == primary.X && entity.Y == primary.Y;
        CombatTrace.Write("combat.pole.splash",
            ("atk", player.ObjectId),
            ("primary", primary.ObjectId),
            ("cand", candidateId),
            ("px", player.X), ("py", player.Y),
            ("ex", ex), ("ey", ey),
            ("dist", dist),
            ("reach", reach),
            ("bearing", double.IsNaN(bearingDeg) ? null : Math.Round(bearingDeg, 2)),
            ("angleDiff", double.IsNaN(angleDiffDeg) ? null : Math.Round(angleDiffDeg, 2)),
            ("heading", player.Heading),
            ("arc", attackArc > 0 ? attackArc : ps.PowerAttackAngle),
            ("atkCountMax", ps.AtkCountMax),
            ("splashCap", splashCap),
            ("queued", queued),
            ("coLocPlayer", coLocatedPlayer),
            ("coLocPrimary", coLocatedPrimary),
            ("reason", reason));
    }

    [ThreadStatic] static List<int>? t_splashCandidates;

    /// <summary>
    /// Mobius Confuse (instant): chance-gated CONFUSED slot, then the victim attacks a random nearby creature.
    /// </summary>
    internal void ApplyConfuse(ZoneEntity caster, ZoneEntity target, SkillEffectCatalog.Effect effect, int skillId, long now)
    {
        if (target.Dead || target.CurHp <= 0)
            return;
        if (target.NpcType is "RaidBoss" or "GrandBoss" || target.RaidMinion)
            return;
        if (EffectChanceFails(caster, effect))
            return;
        int timeSec = effect.ReadExtraInt("abnormalTime");
        if (timeSec <= 0)
            timeSec = effect.ReadExtraInt("time");
        if (timeSec <= 0)
            timeSec = 20;
        long until = now + timeSec * 1000L;
        target.Abnormals.RemoveAll(a => a.Slot.Equals("CONFUSED", StringComparison.OrdinalIgnoreCase));
        target.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = skillId,
            Value = 1,
            SkillLevel = 1,
            Slot = "CONFUSED",
            ExpiresAtUnixMs = until
        });
        _byId.Join(target, ActiveSets.WithAbnormals);
        FanoutAbnormal(target);

        int range = 2000;
        var template = _game.Skills.Require(skillId);
        if (template.EffectRange > 0)
            range = template.EffectRange;
        var candidates = new List<ZoneEntity>();
        foreach (var entity in _byId.Values)
        {
            if (ReferenceEquals(entity, target) || entity.Dead || entity.CurHp <= 0)
                continue;
            if (entity.Kind == ZoneEntityKind.Npc && !entity.Attackable)
                continue;
            if (entity.Kind != ZoneEntityKind.Npc && entity.Kind != ZoneEntityKind.Player)
                continue;
            if (!ZoneCombat.InCastRange(target.X, target.Y, entity.X, entity.Y, range))
                continue;
            candidates.Add(entity);
        }
        if (candidates.Count == 0)
            return;
        var pick = candidates[Rng(_combatRandom, target).Next(candidates.Count)];
        if (target.Kind == ZoneEntityKind.Npc && target.Attackable)
        {
            AddHate(target, pick, hate: 10_000, allowNpcAttacker: true);
            if (!target.Running)
            {
                target.Running = true;
                FanoutMoveType(target);
            }
        }
        else if (target.Session is { } session)
        {
            target.Intent.AutoAttackForced = true;
            target.Intent.AutoAttackTargetId = pick.ObjectId;
            SetPlayerCombatTarget(session, target, pick);
        }
    }

}
