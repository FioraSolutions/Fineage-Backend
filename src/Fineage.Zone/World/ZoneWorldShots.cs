using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Inventory;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius SoulShots / SpiritShot / BlessedSpiritShot item handlers and RequestAutoSoulShot:
/// using a shot charges the equipped weapon (consumes weapon soulshots / spiritshots count), the next swing or
/// physical skill fires the soulshot, the next magic skill fires the spiritshot. With auto enabled the weapon is
/// recharged right after each discharge (Mobius rechargeShots) until the stack runs out.
/// </summary>
public sealed partial class ZoneWorld
{
    public const int SysMsgSoulshotGradeMismatch = 337;
    public const int SysMsgNotEnoughSoulshots = 338;
    public const int SysMsgCannotUseSoulshots = 339;
    public const int SysMsgSoulshotEnabled = 342;
    public const int SysMsgSpiritshotGradeMismatch = 530;
    public const int SysMsgNotEnoughSpiritshots = 531;
    public const int SysMsgCannotUseSpiritshots = 532;
    public const int SysMsgSpiritshotEnabled = 533;
    public const int SysMsgAutoShotOn = 1433;
    public const int SysMsgAutoShotOff = 1434;
    /// <summary>Spirit charge on <see cref="ZoneEntity.SpiritshotCharge"/>.</summary>
    public const int SpiritCharge = 1, BlessedSpiritCharge = 2;
    /// <summary>Mobius item_skill per grade (No grade, D … S).</summary>
    static readonly int[] SoulshotSkillByGrade = [2039, 2150, 2151, 2152, 2153, 2154];
    static readonly int[] SpiritshotSkillByGrade = [2047, 2155, 2156, 2157, 2158, 2159];
    static readonly int[] BlessedSpiritshotSkillByGrade = [2061, 2160, 2161, 2162, 2163, 2164];

    /// <summary>Mobius NPC item_skill glow when a soulshot/spiritshot fires (players get this on charge).</summary>
    internal void FanoutNpcShotGlow(ZoneEntity npc, bool soul)
    {
        int grade = NpcShotGrade(npc);
        int[] table = soul ? SoulshotSkillByGrade : SpiritshotSkillByGrade;
        int skill = table[Math.Clamp(grade, 0, table.Length - 1)];
        var netWatchers = NetWatchersOf(npc);
        if (netWatchers is not { Count: > 0 })
            return;
        NetBridge?.FanoutMagicSkillUse(netWatchers, new MagicSkillUseMsg
        {
            CasterObjectId = npc.ObjectId,
            CasterPos = npc.ToWorldPoint(),
            TargetObjectId = npc.ObjectId,
            TargetPos = npc.ToWorldPoint(),
            SkillId = skill,
            SkillLevel = 1,
            HitTimeMs = 0,
            CastTimeMs = 0
        });
    }

    /// <summary>Approximate weapon crystal grade from mob level when the template has no grade (Mobius glow ids 2039–2154).</summary>
    static int NpcShotGrade(ZoneEntity npc) => Math.Clamp((npc.Level + 4) / 20, 0, SoulshotSkillByGrade.Length - 1);

    internal static bool IsShot(ItemTemplate t) =>
        t.IsSoulshot || t.IsSpiritshot || t.IsBlessedSpiritshot || IsBeastShot(t.Id);

    /// <summary>Mobius: one auto slot per kind (player soul, player spirit, beast soul, beast spirit).</summary>
    static bool SameAutoSlot(ItemTemplate a, ItemTemplate b)
    {
        if (IsBeastShot(a.Id) || IsBeastShot(b.Id))
            return IsBeastShot(a.Id) && IsBeastShot(b.Id) && IsBeastSoulshot(a.Id) == IsBeastSoulshot(b.Id);
        return a.IsSoulshot == b.IsSoulshot;
    }

    /// <summary>Charges the weapon with <paramref name="shot"/>. <paramref name="quiet"/> (auto recharge) skips the refusal notices.</summary>
    bool TryChargeShot(ZoneSession session, ZoneEntity player, ItemInstance shot, bool quiet)
    {
        var t = shot.Template;
        if (IsBeastShot(t.Id))
            return TryChargeBeastShot(session, player, shot, quiet, manualEnableAuto: false);
        bool soul = t.IsSoulshot;
        // Mobius OlympiadDisableBlessedSpiritShots: no blessed spiritshot charge inside an arena (auto use included).
        if (t.IsBlessedSpiritshot && _olympiadArena.Contains(player.ObjectId) && _olympiadDisableBlessedSpiritshots)
        {
            if (!quiet)
                ShotNotice(session, OlympiadUseItemMessage, "You cannot use that item in a Grand Olympiad Games match.");
            return false;
        }
        var weapon = player.Inventory!.GetEquipped(PaperdollSlot.RHand)?.Template;
        int need = weapon == null || weapon.Kind != ItemKind.Weapon ? 0 : soul ? weapon.Soulshots : weapon.Spiritshots;
        bool alreadyCharged = soul ? player.SoulshotCharged : player.SpiritshotCharge > 0;
        int haveCount = player.Inventory.FindByItemId(shot.ItemId)?.Count ?? 0;
        switch (ShotRules.ChargeError(need, weapon != null && weapon.Crystal == t.ShotGrade, alreadyCharged, haveCount))
        {
            case ShotRules.ChargeDeny.CannotUse:
                if (!quiet)
                    ShotNotice(session, soul ? SysMsgCannotUseSoulshots : SysMsgCannotUseSpiritshots,
                        soul ? "Cannot use soulshots." : "Cannot use spiritshots.");
                return false;
            case ShotRules.ChargeDeny.GradeMismatch:
                if (!quiet)
                    ShotNotice(session, soul ? SysMsgSoulshotGradeMismatch : SysMsgSpiritshotGradeMismatch,
                        soul ? "The soulshot you are attempting to use does not match the grade of your equipped weapon."
                             : "Your spiritshot does not match the weapon's grade.");
                return false;
            case ShotRules.ChargeDeny.AlreadyCharged:
                return false; // Mobius: already charged, nothing consumed
            case ShotRules.ChargeDeny.NotEnough:
                ShotNotice(session, soul ? SysMsgNotEnoughSoulshots : SysMsgNotEnoughSpiritshots,
                    soul ? "You do not have enough soulshots for that." : "You do not have enough spiritshots for that.");
                // Mobius: auto use switches itself off when the stack cannot pay for a charge.
                if (player.AutoShots.Remove(shot.ItemId))
                    SendAutoShotState(session, player, shot.ItemId, t.Name, false);
                return false;
        }

        ItemInstance? stack = null;
        bool removed = false;
        bool charged = false;
        RecordBagChange(
            player,
            LedgerTxKind.Consume,
            Consumed,
            () =>
            {
                charged = player.Inventory.TryConsume(shot.ItemId, need, out stack, out removed) && stack != null;
                return shot.ItemId;
            },
            id => id);
        if (!charged || stack == null)
        {
            // Race with concurrent consume: treat as not enough.
            ShotNotice(session, soul ? SysMsgNotEnoughSoulshots : SysMsgNotEnoughSpiritshots,
                soul ? "You do not have enough soulshots for that." : "You do not have enough spiritshots for that.");
            if (player.AutoShots.Remove(shot.ItemId))
                SendAutoShotState(session, player, shot.ItemId, t.Name, false);
            return false;
        }

        if (soul)
            player.SoulshotCharged = true;
        else
            player.SpiritshotCharge = t.IsBlessedSpiritshot ? BlessedSpiritCharge : SpiritCharge;
        var update = InventoryMessages.Update(removed ? InventoryChange.Remove : InventoryChange.Modify, stack);
        ShotNotice(session, soul ? SysMsgSoulshotEnabled : SysMsgSpiritshotEnabled,
            soul ? "Your soulshots are enabled." : "Your spiritshot has been enabled.");

        // Mobius broadcasts MagicSkillUse(item_skill) for the weapon glow.
        int[] table = soul ? SoulshotSkillByGrade : t.IsBlessedSpiritshot ? BlessedSpiritshotSkillByGrade : SpiritshotSkillByGrade;
        int skill = table[Math.Clamp((int)t.ShotGrade, 0, table.Length - 1)];
        var cast = new MagicSkillUseMsg
        {
            CasterObjectId = player.ObjectId,
            CasterPos = player.ToWorldPoint(),
            TargetObjectId = player.ObjectId,
            TargetPos = player.ToWorldPoint(),
            SkillId = skill,
            SkillLevel = 1,
            HitTimeMs = 0,
            CastTimeMs = 0
        };
        var netWatchers = NetWatchersOf(player);
        NetBridge?.FanoutMagicSkillUse(netWatchers, new MagicSkillUseMsg
        {
            CasterObjectId = player.ObjectId,
            CasterPos = player.ToWorldPoint(),
            TargetObjectId = player.ObjectId,
            TargetPos = player.ToWorldPoint(),
            SkillId = skill,
            SkillLevel = 1,
            HitTimeMs = 0,
            CastTimeMs = 0
        });

        SaveInventory(session, player.Inventory);
        ZoneLog.Info($"shot object={player.ObjectId} item={shot.ItemId} consumed={need} left={(removed ? 0 : stack.Count)} auto={quiet}");
        if (removed && player.AutoShots.Remove(shot.ItemId))
            SendAutoShotState(session, player, shot.ItemId, t.Name, false);
        return true;
    }

    /// <summary>Mobius RequestAutoSoulShot (type 1 on / 0 off) for a shot item the player carries.</summary>
    public Task<string?> TryAutoSoulShotAsync(ZoneSession session, int itemId, bool enable, CancellationToken ct)
    {
        // Charge can consume shot stacks → SaveInventory after the change (B8).
        return Task.FromResult(WithDeferredInventoryPersist(() => TryAutoSoulShot(session, itemId, enable)));
    }

    string? TryAutoSoulShot(ZoneSession session, int itemId, bool enable)
    {
        if (!TryLivePlayer(session, out var player, out var error))
            return error;
        var stack = player.Inventory!.FindByItemId(itemId);
        if (!enable)
        {
            if (player.AutoShots.Remove(itemId))
                SendAutoShotState(session, player, itemId, stack?.Template.Name ?? "", false);
            return null;
        }
        if (ShotRules.AutoEnableError(
                stack != null,
                stack != null && IsShot(stack.Template),
                stack != null && IsBeastShot(stack.ItemId),
                player.SummonObjectId > 0) is { } autoError)
            return autoError;
        var liveStack = stack!;
        if (IsBeastShot(itemId))
        {
            if (ValidateBeastAutoEnable(session, player, liveStack) is { } beastEnableError)
                return beastEnableError;
        }
        // Mobius: one auto slot per shot kind; switching grades (or the other beast shot of that kind) replaces the old one.
        foreach (int other in player.AutoShots.ToList())
        {
            var o = player.Inventory.FindByItemId(other)?.Template;
            if (o == null || SameAutoSlot(o, liveStack.Template))
            {
                player.AutoShots.Remove(other);
                SendAutoShotState(session, player, other, o?.Name ?? "", false);
            }
        }
        player.AutoShots.Add(itemId);
        SendAutoShotState(session, player, itemId, liveStack.Template.Name, true);
        if (IsBeastShot(itemId))
            TryChargeBeastShot(session, player, liveStack, quiet: false, manualEnableAuto: false);
        else
            TryChargeShot(session, player, liveStack, quiet: false);
        return null;
    }

    /// <summary>Mobius rechargeShots after a discharge: charge again from each auto-enabled stack.</summary>
    /// <remarks>
    /// A recharge consumes shot stacks through the economy ledger. Ledger moves are numbered on the scheduler
    /// thread, so they are forbidden inside a region body (<c>pending-hits</c>, <c>melee-hits</c>, …). The hit that
    /// discharged the shot must finish first (damage roll, <c>MagicSkillLaunched</c>, death messages); the bag write
    /// runs at the stage barrier on the scheduler thread, same pattern as cast consumables at cast start (#skill-item).
    /// </remarks>
    void RechargeAutoShots(ZoneEntity player) => AtBarrier(() => RechargeAutoShotsCore(player));

    void RechargeAutoShotsCore(ZoneEntity player)
    {
        if (player.AutoShots.Count == 0 || player.Session == null || player.Inventory == null)
            return;
        foreach (int itemId in player.AutoShots.ToList())
        {
            var stack = player.Inventory.FindByItemId(itemId);
            if (stack == null)
            {
                player.AutoShots.Remove(itemId);
                if (!IsBeastShot(itemId))
                    SendAutoShotState(player.Session, player, itemId, "", false);
                continue;
            }
            if (IsBeastShot(itemId))
                continue;
            TryChargeShot(player.Session, player, stack, quiet: true);
        }
    }

    internal bool ConsumesSpiritshotOnEffect(SkillDefinition template) =>
        ZoneCombat.ShotCastRules.ConsumesSpiritshotOnEffect(template);

    /// <summary>Spend a captured soulshot or spiritshot after a skill effect lands (aCis onMagicHitTimer).</summary>
    internal void DischargeCastShots(ZoneEntity holder, bool soulshot, int spiritshotCharge)
    {
        if (holder.Summon != null && OwnerOf(holder) is { } summonOwner)
        {
            if (soulshot)
                holder.SoulshotCharged = false;
            if (spiritshotCharge > 0)
                holder.SpiritshotCharge = 0;
            if (soulshot || spiritshotCharge > 0)
                RechargeBeastShots(summonOwner, physical: soulshot, magic: spiritshotCharge > 0);
            return;
        }
        if (soulshot)
            holder.SoulshotCharged = false;
        if (spiritshotCharge > 0)
            holder.SpiritshotCharge = 0;
        if (soulshot || spiritshotCharge > 0)
            RechargeAutoShots(holder);
    }

    /// <summary>Test seam: fire the soulshot charge as a swing would, then run the auto recharge.</summary>
    internal void DischargeSoulshot(ZoneEntity player)
    {
        using (_affinity.Step())
        {
            player.SoulshotCharged = false;
            RechargeAutoShots(player);
        }
    }

    void SendAutoShotState(ZoneSession session, ZoneEntity player, int itemId, string name, bool enabled)
    {
        NetBridge?.FanoutAutoSoulShot([player.ObjectId], itemId, enabled);
        ShotNotice(session, enabled ? SysMsgAutoShotOn : SysMsgAutoShotOff,
            $"The automatic use of {name} has been {(enabled ? "activated" : "deactivated")}.");
    }

    void ShotNotice(ZoneSession session, int id, string text)
    {
        NetBridge?.FanoutSystemMessage([session.ObjectId], new SystemMessageMsg
        {
            Id = id,
            Text = text,
            Params = []
        });
    }
}
