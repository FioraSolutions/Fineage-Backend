using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Fineage.Zone.Punishment;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>no_escape_*</c> script zones (data/zone-types.json ids 10501–10508).</summary>
    static readonly int[] NoEscapeZoneIds = [10501, 10502, 10503, 10504, 10505, 10506, 10507, 10508];

    readonly AcisSkillJavaCastGatesCatalog _acisJavaCastGates = AcisSkillJavaCastGatesCatalog.LoadDefault();
    ZoneEntity? ResolveSkillConditionTarget(
        ZoneSession session,
        ZoneEntity player,
        SkillUseIntent request,
        Fineage.Game.Skills.SkillDefinition template)
    {
        int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
        if (targetId <= 0 && template.TargetType.Equals("SELF", StringComparison.OrdinalIgnoreCase))
            targetId = player.ObjectId;
        if (targetId <= 0)
            return null;
        return _byId.TryGetValue(targetId, out var target) ? target : null;
    }

    internal bool SkillCastConditionsMet(
        ZoneSession session,
        ZoneEntity player,
        ZoneEntity? target,
        Fineage.Game.Skills.SkillDefinition template,
        int skillId,
        out int? refusalMessageId,
        out bool refusalAddSkillName,
        bool skipResurrectionJavaGate = false)
    {
        refusalMessageId = null;
        refusalAddSkillName = false;
        // Mobius fishing skills (1312–1314): cast gates are handled on the fishing path; do not run skill castCondition here.
        if (IsFishingSkill(skillId))
            return true;

        // aCis L2Skill.getWeaponDependancy before cond-tree checks (Focused Force / Sonic Focus weapon gates).
        if (template.UsingKinds.Length > 0 && !Wearing(player, template.UsingKinds))
        {
            refusalMessageId = SysMsgUnsuitableTerms;
            refusalAddSkillName = true;
            return false;
        }

        if (template.CastConditionBlocks.Count > 0)
        {
            int skillLevel = player.KnownSkills.GetValueOrDefault(skillId, 1);
            var ctx = new SkillCastCtx(this, player, target, skillId, skillLevel);
            foreach (var block in template.CastConditionBlocks)
            {
                if (SkillCastConditionEvaluator.Met(block.Condition, ctx))
                    continue;
                refusalMessageId = ctx.RefusalMessageId ?? block.MsgId;
                refusalAddSkillName = ctx.RefusalMessageId != null ? ctx.RefusalAddSkillName : block.AddSkillName;
                return false;
            }
        }

        if (_summonSkills.Find(skillId) != null && SummonOf(player) != null)
        {
            refusalMessageId = SkillCastConditionRefusal.MultiplePetsOrServitors;
            return false;
        }

        if (!AcisJavaCastGatesMet(session, player, target, template, skillId, skipResurrectionJavaGate))
        {
            refusalMessageId = SysMsgUnsuitableTerms;
            refusalAddSkillName = true;
            return false;
        }

        // Player gates already encoded in aCis castCondition — Mobius playerConditions are separate symbol/seed skills.
        if (template.CastConditionBlocks.Count > 0)
            return true;

        return PlayerConditionsMet(session, player, template);
    }

    internal static void SendCastConditionRefusal(
        ZoneWorld world,
        ZoneSession session,
        int msgId,
        bool addSkillName,
        string skillOrItemName)
    {
        switch (msgId)
        {
            case SkillCastConditionRefusal.MultiplePetsOrServitors:
                world.SelfLine(session, msgId, "You may not use multiple pets or servitors at the same time.");
                return;
            case SkillCastConditionRefusal.OlympiadSkillBlocked:
                world.SelfLine(session, msgId, "You cannot use that skill in a Grand Olympiad Games match.");
                return;
            case SkillCastConditionRefusal.InventoryFull:
                world.SelfLine(session, msgId, "Your inventory is full.");
                return;
            case SysMsgUnsuitableTerms:
                world.SelfLine(session, SysMsgUnsuitableTerms,
                    $"{skillOrItemName} cannot be used due to unsuitable terms.", skillOrItemName);
                return;
            default:
                if (addSkillName)
                    world.SelfLine(session, SysMsgUnsuitableTerms,
                        $"{skillOrItemName} cannot be used due to unsuitable terms.", skillOrItemName);
                else
                    world.SelfLine(session, msgId, "The conditions required to use this skill are not met.");
                return;
        }
    }

    /// <summary>Item skills (2000+): same ordered aCis blocks as combat skills, before stack consume.</summary>
    internal bool ItemSkillCastConditionsMet(
        ZoneSession session,
        ZoneEntity player,
        SkillDefinition template,
        int skillId,
        string itemName,
        ZoneEntity? conditionTarget,
        bool skipResurrectionJavaGate,
        out int? refusalMessageId,
        out bool refusalAddSkillName)
    {
        if (!SkillCastConditionsMet(session, player, conditionTarget ?? player, template, skillId,
                out refusalMessageId, out refusalAddSkillName, skipResurrectionJavaGate))
            return false;
        return true;
    }

    /// <summary>
    /// aCis Java gates with no XML <c>&lt;cond&gt;</c> counterpart (Return escape rules, Sweeper, TARGET_UNDEAD, …).
    /// Mobius previously mirrored several of these as <c>castCondition</c> in skills.json; PR A drops those rows.
    /// </summary>
    bool AcisJavaCastGatesMet(
        ZoneSession session,
        ZoneEntity player,
        ZoneEntity? target,
        SkillDefinition template,
        int skillId,
        bool skipResurrectionJavaGate = false)
    {
        if (_skillEffects.TryEscape(skillId, out _))
        {
            if (!CanEscapeForSkillCheck(player))
                return false;
            foreach (int zoneId in NoEscapeZoneIds)
            {
                if (PlayerInsideMobiusZone(player, zoneId))
                    return false;
            }
        }

        if (_spoilRules.IsSweepSkill(skillId) && target != null && !CanSweepForSkillCheck(player, target))
            return false;

        if (!skipResurrectionJavaGate &&
            _skillEffects.HasResurrection(skillId) &&
            !CanResurrectForSkillCheck(player, target))
            return false;

        if (_summonSkills.Find(skillId) != null)
        {
            if (SummonOf(player) != null || player.Dead)
                return false;
            if (skillId == SummonSiegeGolemSkillId && !CanSummonSiegeGolemForSkillCheck(player))
                return false;
        }

        if (_acisJavaCastGates.RequiresUndeadTarget(skillId))
        {
            if (target == null)
                return false;
            if (!TargetRaceEquals(target, "UNDEAD"))
                return false;
        }

        return true;
    }

    bool TargetRaceEquals(ZoneEntity target, string race)
    {
        string actual = target.Kind == ZoneEntityKind.Player
            ? target.Race switch { 0 => "HUMAN", 1 => "ELF", 2 => "DARKELF", 3 => "ORC", 4 => "DWARF", _ => "" }
            : string.IsNullOrEmpty(target.CreatureRace) ? NpcRaceOf(target) : target.CreatureRace;
        return string.Equals(actual, race, StringComparison.OrdinalIgnoreCase);
    }

    static int RaceIdOf(ZoneEntity entity) =>
        entity.Kind == ZoneEntityKind.Player
            ? entity.Race
            : entity.CreatureRace?.ToUpperInvariant() switch
            {
                "HUMAN" => 0,
                "ELF" => 1,
                "DARKELF" => 2,
                "ORC" => 3,
                "DWARF" => 4,
                "UNDEAD" => 8,
                _ => -1
            };

    internal string NpcRaceOf(ZoneEntity? entity)
    {
        if (entity is not { Kind: ZoneEntityKind.Npc })
            return "";
        var catalog = NpcCatalog.LoadDefault();
        return catalog.ById.TryGetValue(entity.NpcId, out var t) ? (t.Race ?? "") : "";
    }

    internal bool CanSweepForSkillCheck(ZoneEntity player, ZoneEntity? target)
    {
        if (target is not { Kind: ZoneEntityKind.Npc, Attackable: true } || target.CurHp > 0)
            return false;
        long remaining = target.DecayAtMs - NowUnixMs();
        var refusal = _spoilRules.Sweep(true, target.SpoilerObjectId, player.ObjectId,
            SameParty(player.ObjectId, target.SpoilerObjectId), remaining);
        return refusal == Fineage.Game.Services.SweepRefusal.None;
    }

    internal bool CanSummonForSkillCheck(ZoneEntity player) => SummonOf(player) == null && !player.Dead;

    internal bool CanSummonSiegeGolemForSkillCheck(ZoneEntity player) =>
        player.ClanId > 0 && !HasCursedWeapon(player.Inventory) && CastleAtEntity(player) > 0;

    internal bool CanCreateSiegeBaseForSkillCheck(ZoneEntity player) => player.ClanId > 0;

    internal bool CanTakeCastleForSkillCheck(ZoneEntity player) => player.ClanId > 0;

    internal bool CanResurrectForSkillCheck(ZoneEntity player, ZoneEntity? target) =>
        target is { Dead: true, Kind: ZoneEntityKind.Player };

    /// <summary>
    /// Mobius <c>ConditionPlayerInsideZoneId</c> (<c>ConditionPlayerInsideZoneId.java:41-53</c>): true when the
    /// player's own position is inside a loaded zone whose id is <paramref name="zoneId"/>. Mobius iterates
    /// <c>ZoneManager.getZones(creature)</c> — plain geometry over the registered zone rows
    /// (<c>ZoneManager.java:643-655</c>), the same registry every other zone rule reads. That is the whole answer:
    /// it is neither the player's instance id (Mobius has a separate <c>ConditionPlayerInstanceId</c>, and no
    /// Interlude skill uses it) nor a test seam.
    /// <para>
    /// The id is known to exist before any cast: <see cref="SkillZoneConditionValidator"/> rejects a skill catalog
    /// naming a zone row <c>data/zone-types.json</c> does not define, so this method is geometry only and a miss means
    /// the player simply stands outside.
    /// </para>
    /// </summary>
    internal bool PlayerInsideMobiusZone(ZoneEntity player, int zoneId) =>
        zoneId > 0 && ZoneRules.ContainsId(zoneId, player.X, player.Y, player.Z);

    internal bool InSiegeZone(ZoneEntity player) =>
        CastleAtEntity(player) > 0 || SiegeAreas.CastleAt(player.X, player.Y, player.Z) > 0;

    /// <summary>
    /// Mobius <c>ConditionPlayerCanEscape</c> for skill casts (Return, Party Recall, …). Item Scroll of Escape uses
    /// <see cref="ZoneWorldConsumables.TryUseItemAsync"/> and does not consult this gate.
    /// </summary>
    internal bool CanEscapeForSkillCheck(ZoneEntity player)
    {
        if (player.Dead)
            return false;
        if (player.DuelId != 0)
            return false;
        if (PlayerIsFeared(player))
            return false;
        if (player.Mount is { WyvernRent: true })
            return false;
        if (PlayerZoneChecks.IsPlayerJailed(this, player.ObjectId))
            return false;
        if (InOlympiadArena(player.ObjectId) || PlayerInOlympiad(player))
            return false;
        if (OlympiadObserving(player.ObjectId))
            return false;
        if (PlayerZoneChecks.IsInGrandBossZone(this, player.ObjectId))
            return false;
        return true;
    }

    internal bool PlayerIsFeared(ZoneEntity player)
    {
        foreach (var ab in player.Abnormals)
        {
            if (ab.Slot.Equals("TURN_FLEE", StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    sealed class SkillCastCtx(ZoneWorld world, ZoneEntity player, ZoneEntity? target, int skillId, int skillLevel)
        : SkillCastConditionContext
    {
        readonly long _now = world.NowUnixMs();

        public override void LogUnsupported(string message) =>
            ZoneHotPathLogs.SkillCastUnsupported(skillId, skillLevel, message);
        public override int SkillLevel => skillLevel;
        public override bool UsingKinds(string[] kinds) => ConditionUsingItemType.Matches(player.Inventory, kinds);
        public override bool UsingSlot(string[] slots) => ConditionUsingItemType.MatchesSlot(player.Inventory, slots);
        public override int InventoryUsedSlots => player.Inventory?.Items.Count ?? 0;
        public override int InventoryLimit => WarehouseRules.InventorySlots(player.Race);
        public override int LoadPercent
        {
            get
            {
                int max = world.MaxLoadOf(player);
                if (max <= 0) return 0;
                long load = CurrentLoadOf(player);
                return (int)(load * 100 / max);
            }
        }
        public override int HpPercent => player.MaxHp <= 0 ? 0 : (int)(player.CurHp * 100 / player.MaxHp);
        public override int MpPercent => player.MaxMp <= 0 ? 0 : (int)(player.CurMp * 100 / player.MaxMp);
        public override int SoulCharges => player.ForceCharges;
        public override int Level => player.Level;
        public override int Sex => player.Sex;
        public override string RaceName => player.Race switch
        {
            0 => "HUMAN",
            1 => "ELF",
            2 => "DARKELF",
            3 => "ORC",
            4 => "DWARF",
            _ => "HUMAN"
        };
        public override int ElementSeedTotal =>
            Math.Max(SumMobiusElementSeeds(), world.TotalAcisSeedVariousPower(player, _now));

        int SumMobiusElementSeeds()
        {
            int n = 0;
            foreach (var key in player.ElementSeedCounts.Keys)
                n += world.ElementSeedCount(player, key, _now);
            return n;
        }

        public override int ElementSeedCount(string element)
        {
            if (string.IsNullOrWhiteSpace(element))
                return 0;
            string e = element.ToUpperInvariant();
            return Math.Max(world.ElementSeedCount(player, e, _now), world.AcisElementSeedPower(player, e, _now));
        }

        public override int ElementSeedPower(int seedIndex) =>
            world.AcisElementSeedPower(player, seedIndex, _now);

        public override int SpellForceLevel => world.FusionForceLevel(player, 5105, _now);

        public override int BattleForceLevel => world.FusionForceLevel(player, 5104, _now);

        public override bool InOlympiadMode =>
            world.InOlympiadArena(player.ObjectId) || world.PlayerInOlympiad(player);

        public override bool Riding => player.IsMounted;
        public override bool HasActiveEffect(int skillId, int level)
        {
            foreach (var ab in player.Abnormals)
            {
                if (ab.Id == skillId && Math.Max(ab.SkillLevel, ab.Value) >= level && ab.ExpiresAtUnixMs > _now)
                    return true;
            }
            return false;
        }
        public override bool HasActiveSkill(int skillId, int level) =>
            player.KnownSkills.TryGetValue(skillId, out int lv) && lv >= level;
        public override bool InsideZone(int zoneId) => world.PlayerInsideMobiusZone(player, zoneId);
        public override bool CanSweep() => world.CanSweepForSkillCheck(player, target);
        public override bool CanSummon() => world.CanSummonForSkillCheck(player);
        public override bool HasSummon => world.SummonOf(player) != null;
        public override bool CanSummonSiegeGolem() => world.CanSummonSiegeGolemForSkillCheck(player);
        public override bool CanCreateSiegeBase() => world.CanCreateSiegeBaseForSkillCheck(player);
        public override bool CanTakeCastle() => world.CanTakeCastleForSkillCheck(player);
        public override bool CanEscape() => world.CanEscapeForSkillCheck(player);
        public override bool CanResurrect() => world.CanResurrectForSkillCheck(player, target);
        public override bool CanCallPc() => false;
        public override bool InSiegeZone() => world.InSiegeZone(player);
        public override bool RidingStrider => player.Mount is { } m && m.NpcId is 12526 or 12527 or 12528;
        public override bool Flying => player.Mount is { WyvernRent: true };
        public override bool Resting => player.Sitting;
        public override bool Moving => player.MoveActive;
        public override bool Running => player.Running;
        public override bool Standing => !player.Sitting && !player.MoveActive;
        public override bool Chaotic => player.Karma > 0;
        public override bool InClan => world.ClanIdFor(player.ObjectId) > 0;
        public override int ClanHallId => world.PlayerHallId(player);
        public override bool BehindTarget => target != null &&
            ZoneCombat.IsBehind(player.X, player.Y, target.X, target.Y, target.Heading);
        public override bool FrontOfTarget => target != null &&
            ZoneCombat.IsInFrontOf(player.X, player.Y, target.X, target.Y, target.Heading);
        public override string TargetRace => target == null ? "" :
            target.Kind == ZoneEntityKind.Player
                ? target.Race switch { 0 => "HUMAN", 1 => "ELF", 2 => "DARKELF", 3 => "ORC", 4 => "DWARF", _ => "" }
                : string.IsNullOrEmpty(target.CreatureRace) ? world.NpcRaceOf(target) : target.CreatureRace;
        public override int TargetRaceId => target == null ? -1 : RaceIdOf(target);
        public override int TargetHpPercent =>
            target is { MaxHp: > 0 } ? (int)(target.CurHp * 100 / target.MaxHp) : 0;
        public override int TargetNpcId => target?.NpcId ?? 0;
        public override string TargetNpcType => target?.NpcType ?? "";
        public override bool TargetIsPartyMateExceptSelf =>
            target != null && target.Kind == ZoneEntityKind.Player &&
            target.ObjectId != player.ObjectId &&
            world.SameParty(player.ObjectId, target.ObjectId);
        public override bool TargetHasActiveSkill(int skillId)
        {
            if (target == null) return false;
            foreach (var ab in target.Abnormals)
            {
                if (ab.Id == skillId && ab.ExpiresAtUnixMs > _now)
                    return true;
            }
            return false;
        }
        public override bool IsNight => world.IsNight;
    }
}