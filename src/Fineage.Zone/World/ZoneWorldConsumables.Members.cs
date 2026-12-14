using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Inventory;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    /// <summary>Mobius <c>teleToLocation(CLANHALL)</c> for the clan's owned hideout.</summary>
    (int X, int Y, int Z)? ClanHallDestination(ZoneEntity player)
    {
        int hallId = PlayerHallId(player);
        if (hallId <= 0)
            return null;
        if (!_clanHallSpawns.TryResolve(hallId, player.Karma > 0, Rng(_respawnRandom, player), out var point))
            return null;
        return (point.X, point.Y, point.Z);
    }

    int PlayerHallId(ZoneEntity player) =>
        _clan.TryGet(ClanIdFor(player.ObjectId), out var clan) ? clan.D.HallId : 0;

    /// <summary>
    /// Mobius ItemSkills for Scroll of Escape: <c>MagicSkillUse</c> now, consume + <c>teleToLocation(TOWN)</c> at hitTime.
    /// </summary>
    string? TryUseEscapeTown(
        ZoneSession session,
        ZoneEntity player,
        ItemInstance item,
        ItemSkillEffect effect,
        int reuseDelayMs,
        long now)
    {
        if (ConsumableRules.EscapeTownError(player.Dead, now < player.CastingUntilMs) is { } escapeError)
            return escapeError;

        var skill = ItemCastSkill(item, effect);
        int level = Math.Max(1, effect.SkillLevel);
        var (x, y, z) = TownDestination(player);

        // Consume + teleport land together (Mobius destroys the scroll when the cast succeeds).
        BeginTownTeleport(player, skill, level, reuseDelayMs, now, () =>
        {
            if (!player.Inventory!.TryReduce(item, 1, out bool removedEntirely))
                return;

            player.ItemReuseUntilMs[item.ItemId] = NowUnixMs() + Math.Max(0, reuseDelayMs);
            Relocate(player, x, y, z);
            SelfUserInfo(player);
            SaveVitals(session, player);
            SaveInventory(session, player.Inventory);
            ZoneLog.Info($"escape object={session.ObjectId} item={item.ItemId} skill={skill.SkillId} -> {x},{y},{z}");
        });

        return null;
    }

    /// <summary>
    /// The Mobius skill an item casts (ItemSkills): its template must be in <c>skills.json</c>, because the cast's
    /// hit time and name come from it. A missing template is a datapack gap, not something to improvise around.
    /// </summary>
    SkillDefinition ItemCastSkill(ItemInstance item, ItemSkillEffect effect) =>
        CatalogCastSkill(effect.SkillId, $"item {item.ItemId} ({effect.Name})");

    /// <summary>A skill the zone casts on the player's behalf; throws naming the skill and its caster when missing.</summary>
    SkillDefinition CatalogCastSkill(int skillId, string castBy)
    {
        if (skillId <= 0)
            throw new InvalidOperationException($"[town-teleport] {castBy} names no skill id in item-skills.json");
        try
        {
            return _game.Skills.Require(skillId);
        }
        catch (Fineage.Game.RequiredData.RequiredDataException ex)
        {
            throw new InvalidOperationException(
                $"[town-teleport] skill {skillId} cast by {castBy} is missing from skills.json; " +
                "import it from Mobius with tools/import_skills.py --add-missing",
                ex);
        }
    }

    /// <summary>
    /// Shared town teleport: <c>MagicSkillUse</c> now, <paramref name="onLand"/> at the skill's hit time.
    /// Scroll of Escape and the unstuck user command both land through this path.
    /// </summary>
    void BeginTownTeleport(
        ZoneEntity player,
        SkillDefinition skill,
        int level,
        int reuseDelayMs,
        long now,
        Action onLand)
    {
        int skillId = skill.SkillId;
        var times = ZoneCombat.UnscaledSkillCast(skill.HitTimeMsAt(level), skill.CoolTimeMsAt(level));
        int hitTimeMs = times.HitMs;
        var cast = new MagicSkillUseMsg
        {
            CasterObjectId = player.ObjectId,
            CasterPos = player.ToWorldPoint(),
            TargetObjectId = player.ObjectId,
            TargetPos = player.ToWorldPoint(),
            SkillId = skillId,
            SkillLevel = level,
            HitTimeMs = hitTimeMs,
            CastTimeMs = times.CastMs,
            ReuseDelayMs = Math.Max(0, reuseDelayMs)
        };
        FanoutSkill(player, player, cast, targetStatus: null, CasterMpStatus(player));
        player.CastingUntilMs = now + times.CastMs;

        var template = new SkillDefinition(
            skillId,
            skill.Name,
            passive: false,
            operateType: "A1",
            targetType: "SELF",
            castRange: 0,
            reuseDelayMs: Math.Max(0, reuseDelayMs),
            abnormalTimeSeconds: 0,
            isDebuff: false,
            levels: [new SkillLevelData(level, mpConsume: 0, power: 0)])
        {
            MagicType = 1
        };
        ScheduleEffect(player, player, template, level, now, hitTimeMs, (_, __) => onLand());
    }

    /// <summary>Mobius clan-hall Scroll of Escape (skills 2040 / 2177): cast + <c>teleToLocation(CLANHALL)</c> at hitTime.</summary>
    string? TryUseEscapeClanHall(
        ZoneSession session,
        ZoneEntity player,
        ItemInstance item,
        ItemSkillEffect effect,
        int reuseDelayMs,
        long now)
    {
        bool hasHall = PlayerHallId(player) > 0;
        if (ConsumableRules.EscapeClanHallError(player.Dead, now < player.CastingUntilMs, hasHall) is { } escapeError)
            return escapeError;

        var skill = ItemCastSkill(item, effect);
        int skillId = skill.SkillId;
        int level = Math.Max(1, effect.SkillLevel);
        var times = ZoneCombat.UnscaledSkillCast(skill.HitTimeMsAt(level), skill.CoolTimeMsAt(level));
        int hitTimeMs = times.HitMs;
        var dest = ClanHallDestination(player);
        if (dest is not { } loc)
            return ConsumableRules.EscapeNoClanHall;

        var cast = new MagicSkillUseMsg
        {
            CasterObjectId = player.ObjectId,
            CasterPos = player.ToWorldPoint(),
            TargetObjectId = player.ObjectId,
            TargetPos = player.ToWorldPoint(),
            SkillId = skillId,
            SkillLevel = level,
            HitTimeMs = hitTimeMs,
            CastTimeMs = times.CastMs,
            ReuseDelayMs = Math.Max(0, reuseDelayMs)
        };
        FanoutSkill(player, player, cast, targetStatus: null, CasterMpStatus(player));
        player.CastingUntilMs = now + times.CastMs;

        var template = new SkillDefinition(
            skillId,
            skill.Name,
            passive: false,
            operateType: "A1",
            targetType: "SELF",
            castRange: 0,
            reuseDelayMs: Math.Max(0, reuseDelayMs),
            abnormalTimeSeconds: 0,
            isDebuff: false,
            levels: [new SkillLevelData(level, mpConsume: 0, power: 0)])
        {
            MagicType = 1
        };

        ScheduleEffect(player, player, template, level, now, hitTimeMs, (_, __) =>
        {
            if (!player.Inventory!.TryReduce(item, 1, out bool removedEntirely))
                return;

            player.ItemReuseUntilMs[item.ItemId] = NowUnixMs() + Math.Max(0, reuseDelayMs);
            Relocate(player, loc.X, loc.Y, loc.Z);
            SelfUserInfo(player);
            SaveVitals(session, player);
            SaveInventory(session, player.Inventory);
            ZoneLog.Info($"escape_clanhall object={session.ObjectId} item={item.ItemId} skill={skillId} -> {loc.X},{loc.Y},{loc.Z}");
        });

        return null;
    }

    /// <summary>Mobius <c>Heal</c> with a level table: power grows with the caster level (HP potions 1061 … 1065).</summary>
    static int HealByLevel(int level, int basePower, int step) =>
        Math.Max(0, basePower) + Math.Max(0, step) * Math.Max(0, level - 1);

    /// <summary>
    /// Scroll of Resurrection (Mobius item 737 → skill 2014) and Blessed Scroll of Resurrection (3936 → 2049).
    /// <para>
    /// Mobius <c>ItemSkillsTemplate.useItem</c> casts the item's skill with <c>useMagic</c>, so it is an ordinary
    /// <c>PC_BODY</c> cast: the scroll is destroyed by <c>Creature.useMagic</c> when the cast starts, the gesture and
    /// hit time come from the skill (15 s / 3 s), and <c>Resurrection.onStart</c> at hit time calls
    /// <c>reviveRequest</c> on the corpse — the target then answers through ConfirmDlg, it is not revived outright.
    /// </para>
    /// </summary>
    string? TryUsePlayerResurrectScroll(
        ZoneSession session,
        ZoneEntity player,
        ItemInstance item,
        ItemSkillEffect effect,
        int reuseDelayMs,
        long now)
    {
        if (ConsumableRules.EscapeTownError(player.Dead, now < player.CastingUntilMs) is { } gate)
            return gate;

        int targetId = session.SelectedTargetId;
        string itemName = ItemName(session.Language, item.ItemId);
        if (targetId <= 0 || !_byId.TryGetValue(targetId, out var target))
        {
            SelfLine(session, SysMsgUnsuitableTerms, $"{itemName} cannot be used due to unsuitable terms.", itemName);
            return null;
        }
        // Mobius <cond><target npcType="Pet"/> on 2179: a pet-only scroll must not offer a resurrection to a player
        // corpse, and a player-only scroll must not touch a pet. The condition lives in the data row, so this branch
        // reads the original rule instead of comparing item ids.
        bool petOnly = string.Equals(effect.TargetNpcType, "Pet", StringComparison.OrdinalIgnoreCase);
        bool isPet = target.Summon?.Pet != null;
        if (petOnly != isPet)
        {
            SelfLine(session, SysMsgUnsuitableTerms, $"{itemName} cannot be used due to unsuitable terms.", itemName);
            return null;
        }
        if (isPet)
            return TryUsePetResurrectScroll(session, player, item);
        if (target.Kind != ZoneEntityKind.Player || !target.Dead || ReferenceEquals(player, target))
        {
            SelfLine(session, SysMsgUnsuitableTerms, $"{itemName} cannot be used due to unsuitable terms.", itemName);
            return null;
        }
        if (!VisibleTo(player.ObjectId, targetId))
        {
            IncorrectTarget(session);
            return null;
        }
        int castRange = Math.Max(0, effect.CastRange);
        if (castRange > 0 && !InSkillCastRange(player, target, castRange))
            return SkillProtocol.Range;
        if (target.ReviveRequested)
        {
            ShotNotice(session, SysMsgResurrectionAlreadyProposed, "Resurrection has already been proposed.");
            return null;
        }

        int skillId = effect.SkillId;
        int level = Math.Max(1, effect.SkillLevel);
        var castSkill = CatalogCastSkill(skillId, $"item {item.ItemId} ({effect.Name})");
        var times = ZoneCombat.UnscaledSkillCast(castSkill.HitTimeMsAt(level), castSkill.CoolTimeMsAt(level));
        int hitTimeMs = times.HitMs;
        double power = SkillResurrectRestorePercent(player, effect.Power);
        long restoreExp = 0;
        if (target.ExpBeforeDeath > target.Exp && power > 0d)
            restoreExp = (long)Math.Round((target.ExpBeforeDeath - target.Exp) * power / 100d);

        var template = new SkillDefinition(skillId, effect.Name, passive: false,
            operateType: "A1", targetType: "PC_BODY", castRange: castRange,
            reuseDelayMs: Math.Max(0, reuseDelayMs), abnormalTimeSeconds: 0, isDebuff: false,
            levels: [new SkillLevelData(level, mpConsume: 0, power: effect.Power)])
        {
            MagicType = 2
        };

        // Mobius Creature.useMagic destroys the item when the cast starts, not when it lands.
        if (player.Inventory == null || !player.Inventory.TryReduce(item, 1, out bool removedEntirely))
            return InventoryProtocol.NotOwned;
        if (reuseDelayMs > 0)
            player.ItemReuseUntilMs[item.ItemId] = now + reuseDelayMs;
        SaveInventory(session, player.Inventory);

        var cast = BuildCast(player, target, skillId, level, hitTimeMs, times.CastMs, reuseDelayMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, CasterMpStatus(player));
        player.CastingUntilMs = now + times.CastMs;

        // Resurrection.onStart at hit time: reviveRequest on the corpse, which becomes a ConfirmDlg offer.
        string reviverName = player.Name;
        ScheduleEffect(player, target, template, level, now, hitTimeMs, (t, _) =>
        {
            if (!t.Dead || t.Kind != ZoneEntityKind.Player || t.Session == null || t.ReviveRequested)
                return;
            t.ReviveRequested = true;
            t.RevivePower = power;
            NetBridge?.FanoutSystemMessage([t.ObjectId], new SystemMessageMsg
            {
                Id = SysMsgResurrectionOffer,
                Text =
                    $"{reviverName} is making an attempt to resurrect you. If you choose this path, {restoreExp} experience points will be returned to you. Do you want to be resurrected?",
                Params =
                [
                    reviverName,
                    restoreExp.ToString(System.Globalization.CultureInfo.InvariantCulture)
                ]
            });
        }, allowDeadTarget: true);

        ZoneLog.Info($"resurrect_scroll object={session.ObjectId} item={item.ItemId} skill={skillId} " +
                     $"target={target.ObjectId} removed={removedEntirely} hitMs={hitTimeMs}");
        return null;
    }
}