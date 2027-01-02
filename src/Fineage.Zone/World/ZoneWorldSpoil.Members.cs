using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Skills;
using Fineage.Zone.Party;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    void DistributeSweepAdena(ZoneParty party, ZoneEntity sweeper, ZoneEntity corpse, int adena, HashSet<int> touched, int npcId)
    {
        var inRange = new List<ZoneEntity>();
        foreach (int id in party.MemberIds)
        {
            if (!_byId.TryGetValue(id, out var m) || m.Kind != ZoneEntityKind.Player || m.Inventory == null || m.Dead)
                continue;
            if (!InPartyLootRange(corpse, m))
                continue;
            inRange.Add(m);
        }
        if (inRange.Count == 0)
        {
            GrantSweepStack(sweeper, WarehouseRules.AdenaItemId, adena, touched, npcId);
            return;
        }

        int share = PartyLootRules.AdenaShare(adena, inRange.Count);
        if (share <= 0)
            return;
        foreach (var m in inRange)
            GrantSweepStack(m, WarehouseRules.AdenaItemId, share, touched, npcId);
    }

    void GrantSweepStack(ZoneEntity looter, int itemId, int count, HashSet<int> touched, int npcId)
    {
        if (looter.Inventory == null || looter.Session == null || count <= 0)
            return;
        RecordBagChange(
            looter,
            LedgerTxKind.SweepLoot,
            LedgerAccount.Of(SystemAccount.DropSource),
            () =>
            {
                looter.Inventory.Add(itemId, count);
                touched.Add(looter.ObjectId);
                return true;
            },
            _ => npcId);
        SaveInventory(looter.Session, looter.Inventory);
    }

    bool CanReceiveSweep(ZoneEntity player, List<Fineage.Zone.Drops.DropStack> stacks)
    {
        if (player.Inventory == null)
            return false;
        int slots = stacks.Select(s => s.ItemId).Distinct().Count(id => player.Inventory.FindByItemId(id) == null);
        if (player.Inventory.Items.Count + slots > WarehouseRules.InventorySlots(player.Race))
            return false;
        return CanReceiveAnySweepWeight(player, stacks);
    }

    bool CanReceiveAnySweepWeight(ZoneEntity player, List<Fineage.Zone.Drops.DropStack> stacks)
    {
        if (player.Inventory == null)
            return false;
        long incoming = stacks.Sum(s => (long)_weights.Of(s.ItemId) * s.Count);
        int carried = _weights.Load(player.Inventory.Items.Select(item => (item.ItemId, item.Count)));
        return carried + incoming <= MaxLoadOf(player);
    }

    bool CanReceiveOne(int objectId, int itemId, int count, ZoneEntity corpse)
    {
        if (!_byId.TryGetValue(objectId, out var m) || m.Kind != ZoneEntityKind.Player || m.Inventory == null || m.Dead)
            return false;
        if (!InPartyLootRange(corpse, m))
            return false;
        bool newSlot = m.Inventory.FindByItemId(itemId) == null;
        if (newSlot && m.Inventory.Items.Count + 1 > WarehouseRules.InventorySlots(m.Race))
            return false;
        long incoming = (long)_weights.Of(itemId) * count;
        int carried = _weights.Load(m.Inventory.Items.Select(item => (item.ItemId, item.Count)));
        return carried + incoming <= MaxLoadOf(m);
    }

    /// <summary>Skill 254 / 302 (area) / 42 through the normal SkillUse path: MP, reuse, MagicSkillUse fan-out, then spoil/sweep.</summary>
    string? TrySkillUseSpoilOrSweep(ZoneSession session, ZoneEntity player, SkillUseIntent request, SkillDefinition template,
        SkillLevelData levelData, int level, long now, bool sweep)
    {
        bool areaSweep = sweep && SkillDefinition.IsAreaCorpseMobTarget(template.TargetType);
        bool areaSpoil = !sweep && template.TargetType.Equals("AREA", StringComparison.OrdinalIgnoreCase);
        ZoneEntity target;
        if (areaSweep)
        {
            if (!TryResolveAreaCorpseMobHostileTarget(session, player, request, template, now, out var primary,
                    out var areaSweepError, sweepGates: true))
                return areaSweepError;
            target = primary!;
        }
        else
        {
            int targetId = request.TargetObjectId > 0 ? request.TargetObjectId : session.SelectedTargetId;
            if (targetId <= 0 || !_byId.TryGetValue(targetId, out var picked) || !VisibleTo(player.ObjectId, targetId))
                return SkillProtocol.Target;
            target = picked;
        }

        if (sweep && !areaSweep)
        {
            if (!TryValidateMobCorpseForSkill(session, player, target, template, request.SkillId, sweep: true,
                    requireDrainWindow: false, request.PendingTargetWireGeneration, out var sweepError))
                return sweepError;
            if (!TryEnsureSingleCorpseCastRange(session, player, target, request, template, now, out var rangeError))
                return rangeError;
        }
        else if (!sweep && (target.Kind != ZoneEntityKind.Npc || !target.Attackable))
        {
            Notice(session, _spoilRules.Messages.InvalidTarget, "Invalid target.");
            return null;
        }
        else if (!sweep && !InSkillCastRange(player, target, template.CastRange))
        {
            long travelMs = ApproachTarget(player, target, SkillCastReach(template.CastRange, player, target));
            if (travelMs < 0)
                return SkillProtocol.Range;
            player.Intent.AutoAttackTargetId = 0;
            SetPlayerCombatTarget(session, player, target);
            player.Intent.PendingCastSkillId = request.SkillId;
            player.Intent.PendingCastTargetId = target.ObjectId;
            player.Intent.PendingCastAtUnixMs = now + travelMs;
            return null;
        }

        if (!sweep)
        {
            // Pre-cast checks cost nothing (109 / 357); the magic roll and the spoil flag land at hitTime.
            if (target.CurHp <= 0 || target.Dead)
            {
                Notice(session, _spoilRules.Messages.InvalidTarget, "Invalid target.");
                return null;
            }

            if (!areaSpoil && target.SpoilerObjectId != 0)
            {
                Notice(session, _spoilRules.Messages.AlreadySpoiled, "It has already been spoiled.");
                return null;
            }

            if (areaSpoil)
            {
                bool anyVictim = HostileAffectTargets(player, target, template, level)
                    .Any(v => v.Kind == ZoneEntityKind.Npc && v.Attackable && v.CurHp > 0 && !v.Dead);
                if (!anyVictim)
                {
                    Notice(session, _spoilRules.Messages.InvalidTarget, "Invalid target.");
                    return null;
                }
            }
        }

        var casterStatus = PaySkillCost(player, template, levelData);
        var (hitMs, reuseMs, castMs) = ScaledSkillTimes(player, template, level);
        if (reuseMs > 0)
            player.SkillReuseUntilMs[request.SkillId] = now + reuseMs;
        var cast = BuildCast(player, target, request.SkillId, level, hitMs, castMs, reuseMs);
        StopForCast(player, target, now);
        FanoutSkill(player, target, cast, targetStatus: null, casterStatus);
        if (!sweep)
            RefreshSharedOwnerCombatStance(player, now);
        player.CastingUntilMs = now + Math.Max(0, castMs);
        if (sweep)
        {
            session.SelectedTargetId = 0;
            int corpseId = target.ObjectId;
            uint corpseWire = RequireWireGeneration(target);
            ScheduleEffect(player, target, template, level, now, hitMs, (t, at) =>
            {
                if (t.ObjectId != corpseId || RequireWireGeneration(t) != corpseWire || !IsNpcCorpse(t, at))
                    return;
                if (areaSweep)
                {
                    foreach (var corpse in CorpseAffectTargets(player, t, template, level, at))
                        ApplySweep(session, player, corpse);
                }
                else
                    ApplySweep(session, player, t);
            }, allowDeadTarget: true);
        }
        else
            SetPlayerCombatTarget(session, player, target);
        if (!sweep)
        {
            int skillId = request.SkillId;
            // Mobius Spoil effect (instant, physical skill: not interrupted by hits) at hitTime.
            if (areaSpoil)
            {
                ScheduleEffect(player, target, template, level, now, hitMs, (primary, _) =>
                {
                    foreach (var victim in HostileAffectTargets(player, primary, template, level))
                    {
                        if (victim.Kind != ZoneEntityKind.Npc || !victim.Attackable || victim.Dead || victim.CurHp <= 0)
                            continue;
                        ApplySpoil(session, player, victim, forced: false, skillId, level);
                    }
                });
            }
            else
            {
                ScheduleEffect(player, target, template, level, now, hitMs,
                    (t, _) => ApplySpoil(session, player, t, forced: false, skillId, level));
            }
        }
        return null;
    }

    /// <summary>Test: spoil without the magic roll (replaces the retired admin spoil opcode).</summary>
    internal bool TrySpoilNpc(ZoneEntity player, ZoneEntity target)
    {
        if (player.Session == null)
            return false;
        return RunOnWorldThread(() =>
            ApplySpoil(player.Session, player, target, forced: true, skillId: 254, level: 1));
    }

    /// <summary>Test: first live attackable NPC (spoil target).</summary>
    internal ZoneEntity? FirstAttackableNpc() =>
        RunOnWorldThread(() => _byId.Values.FirstOrDefault(e => e.Kind == ZoneEntityKind.Npc && e.Attackable && e.CurHp > 0));

    /// <summary>Test hook: up to <paramref name="take"/> living attackable NPCs.</summary>
    internal List<ZoneEntity> LivingAttackableNpcs(int take = 2) =>
        RunOnWorldThread(() => _byId.Values
            .Where(e => e.Kind == ZoneEntityKind.Npc && e.Attackable && e.CurHp > 0)
            .Take(take)
            .ToList());

    /// <summary>Test hook: first living attackable NPC with <paramref name="npcId"/>.</summary>
    internal ZoneEntity? LivingAttackableNpc(int npcId) =>
        RunOnWorldThread(() => _byId.Values.FirstOrDefault(e =>
            e.Kind == ZoneEntityKind.Npc && e.Attackable && e.CurHp > 0 && e.NpcId == npcId));

    /// <summary>Test: kill an NPC through the normal death path (corpse, drops, spoil roll, decay timer).</summary>
    internal void KillNpcOnDeathPath(ZoneEntity npc, ZoneEntity killer) =>
        RunOnWorldThread(() =>
        {
            npc.CurHp = 0;
            RemoveDeadNpc(npc, killer);
        });

    /// <summary>Test: run corpse decay at the kit clock.</summary>
    internal void TickCorpseDecayNow() => RunOnWorldThread(() => TickCorpseDecay(NowUnixMs()));
}
