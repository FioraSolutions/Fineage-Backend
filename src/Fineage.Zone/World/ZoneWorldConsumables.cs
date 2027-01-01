using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Inventory;
using Fineage.Zone.Simulation;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius <c>UseItem</c> for non-equippable items (<c>handler="ItemSkills"</c>): potions, Scroll of Escape,
/// scrolls of recovery, compressed shot packages.
/// <para>
/// Mobius flow: <c>RequestItemUse</c> → <c>ItemHandler.useItem(player, item, ctrl)</c> → <c>ItemSkillsTemplate</c>
/// casts each <c>item_skill</c> on the player and, when the cast lands,
/// <c>player.destroyItem("Consume", item.getObjectId(), 1, player, false)</c>. The zone executes the flattened
/// effect list from <c>data/item-skills.json</c> and consumes one item, so a stack drains one per use.
/// </para>
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Mobius SystemMessageId 113 "This item cannot be used due to unsuitable terms."</summary>
    public const int SysMsgItemCannotBeUsed = 113;

    /// <summary>Returned when the item's own reuse delay has not expired yet (Mobius <c>ItemTemplate</c> reuse).</summary>
    public const string InventoryReuse = ConsumableRules.InventoryReuse;

    bool IsConsumable(int itemId) => _itemSkills.TryGet(itemId, out _);

    /// <summary>Cast-condition target for item skills: resurrection uses the selected corpse; self effects use the player.</summary>
    ZoneEntity? ResolveItemSkillConditionTarget(ZoneSession session, ItemSkillEffect effect)
    {
        if (!string.Equals(effect.Kind, "resurrection", StringComparison.OrdinalIgnoreCase))
            return null;
        int targetId = session.SelectedTargetId;
        return targetId > 0 && _byId.TryGetValue(targetId, out var target) ? target : null;
    }

    /// <summary>
    /// Runs the item's skill list and consumes one. Returns null on success or an
    /// <see cref="InventoryProtocol"/> / <see cref="InventoryReuse"/> code the Net client turns into a chat line.
    /// </summary>
    string? TryUseConsumable(ZoneSession session, ZoneEntity player, ItemInstance item)
    {
        bool known = _itemSkills.TryGet(item.ItemId, out var use);
        long now = NowUnixMs();
        // Mobius keeps one reuse stamp per item id on the character; a stack shares that timer.
        bool onReuse = known
            && use!.ReuseDelayMs > 0
            && player.ItemReuseUntilMs.TryGetValue(item.ItemId, out long reuseUntil)
            && reuseUntil > now;
        if (ConsumableRules.UsePrecheckError(known, onReuse) is { } precheck)
            return precheck;

        string itemName = ItemName(session.Language, item.ItemId);
        foreach (var effect in use!.Effects)
        {
            if (effect.SkillId <= 0)
                continue;
            SkillDefinition skill;
            try
            {
                skill = CatalogCastSkill(effect.SkillId, $"item {item.ItemId} ({effect.Name})");
            }
            catch (InvalidOperationException)
            {
                continue;
            }

            bool resurrectionEffect = string.Equals(effect.Kind, "resurrection", StringComparison.OrdinalIgnoreCase);
            if (!ItemSkillCastConditionsMet(session, player, skill, skill.SkillId, itemName,
                    ResolveItemSkillConditionTarget(session, effect),
                    skipResurrectionJavaGate: resurrectionEffect,
                    out int? refuseMsg, out bool refuseAddSkillName))
            {
                if (refuseMsg is int msgId)
                    SendCastConditionRefusal(this, session, msgId, refuseAddSkillName, itemName);
                else
                    SendCastConditionRefusal(this, session, SysMsgItemCannotBeUsed, addSkillName: true, itemName);
                return InventoryProtocol.ConditionRestricted;
            }
        }

        // Scroll of Escape / Blessed SOE: cast gesture + hitTime teleport (skills 2013 / 2036 are not in skills.json).
        if (use!.Effects is [{ Kind: "escapeTown" } escape])
            return TryUseEscapeTown(session, player, item, escape, use.ReuseDelayMs, now);
        if (use!.Effects is [{ Kind: "escapeClanHall" } escapeHall])
            return TryUseEscapeClanHall(session, player, item, escapeHall, use.ReuseDelayMs, now);
        // Scroll of Resurrection (737 → 2014) / Blessed (3936 → 2049): a PC_BODY cast on the selected corpse.
        // Mobius routes them through the same ItemSkills handler, so they land here rather than in the instant effects.
        if (use!.Effects is [{ Kind: "resurrection" } resurrect])
            return TryUsePlayerResurrectScroll(session, player, item, resurrect, use.ReuseDelayMs, now);

        // Effects are resolved first so an unsupported one leaves the stack untouched instead of eating the potion.
        bool vitals = false, abnormals = false, moved = false, penaltyCleared = false;
        int hpTotal = 0, mpTotal = 0, cpTotal = 0;
        List<(int ItemId, int Count)>? grants = null;
        bool emptyBox = false;
        (int X, int Y, int Z)? destination = null;

        foreach (var effect in use.Effects)
        {
            switch (effect.Kind)
            {
                case "buff":
                    // Mobius ItemSkills casts the item skill on its owner, so the abnormal and the cast gesture are the
                    // same pair a normal self-buff produces (CastBuff fans MagicSkillUse as well).
                    CastBuff(player, player, effect.SkillId,
                        Math.Max(1, effect.SkillLevel),
                        Math.Max(1, effect.AbnormalLevel),
                        Math.Max(1, effect.DurationSeconds));
                    abnormals = true;
                    break;
                case "healOverTime":
                    // aCis EffectHealOverTime.onActionTime — periodic heals from data/skill-hots.json (not upfront power*ticks).
                    if (!_skillHots.TryGet(effect.SkillId, out _))
                    {
                        ZoneLog.Error(
                            $"consumable item={item.ItemId} skill={effect.SkillId} missing HOT row in {SkillHotCatalog.FileName}");
                        return InventoryProtocol.ConditionRestricted;
                    }
                    CastBuff(player, player, effect.SkillId,
                        Math.Max(1, effect.SkillLevel),
                        Math.Max(1, effect.AbnormalLevel),
                        Math.Max(1, effect.DurationSeconds));
                    long hotNow = NowUnixMs();
                    foreach (var ab in player.Abnormals)
                    {
                        if (ab.Id != effect.SkillId)
                            continue;
                        InitHotOnAbnormal(ab, effect.SkillId, effect.SkillLevel, hotNow);
                    }
                    abnormals = true;
                    break;
                case "heal":
                    hpTotal += Math.Max(0, effect.Power);
                    vitals = true;
                    break;
                case "manaHeal":
                    mpTotal += Math.Max(0, effect.Power);
                    vitals = true;
                    break;
                case "healPercent":
                    hpTotal += ConsumableRules.PercentHeal(player.CurHp, player.MaxHp, effect.Power);
                    vitals = true;
                    break;
                case "manaHealPercent":
                    mpTotal += ConsumableRules.PercentHeal(player.CurMp, player.MaxMp, effect.Power);
                    vitals = true;
                    break;
                case "healByLevel":
                    hpTotal += HealByLevel(player.Level, effect.Power, effect.SkillLevel);
                    vitals = true;
                    break;
                case "cpHeal":
                    cpTotal += Math.Max(0, effect.Power);
                    vitals = true;
                    break;
                case "cpHealPercent":
                    cpTotal += ConsumableRules.PercentHeal(player.CurCp, player.MaxCp, effect.Power);
                    vitals = true;
                    break;
                case "escapeTown":
                    // Mixed-effect items with escapeTown still teleport instantly; pure SOE uses TryUseEscapeTown.
                    destination = TownDestination(player);
                    moved = true;
                    break;
                case "teleport":
                    destination = (effect.X, effect.Y, effect.Z);
                    moved = true;
                    break;
                case "dispel":
                    // No poison/bleed debuff exists in the zone yet, so the antidote clears nothing but is still drunk.
                    abnormals |= ZoneAbnormals.DispelBySlot(player.Abnormals, effect.Slot, effect.Count) > 0;
                    break;
                case "restoration":
                    if (effect.ItemId > 0 && Grantable(effect.ItemId))
                        (grants ??= []).Add((effect.ItemId, Math.Max(1, effect.Count)));
                    break;
                case "restorationRandom":
                    // Mobius RestorationRandom: one roll in [0,100) lands in one group's slice of the roulette.
                    if (RollRestoration(effect.Groups) is { } group)
                    {
                        foreach (var grant in group.Items)
                        {
                            if (grant.ItemId > 0 && grant.Count > 0 && Grantable(grant.ItemId))
                                (grants ??= []).Add((grant.ItemId, grant.Count));
                        }
                    }
                    else
                        emptyBox = true;
                    break;
                case "recovery":
                    // Mobius EffectRecovery on Scroll: Recovery — clear the Death Penalty level.
                    if (player.DeathPenaltyLevel > 0)
                    {
                        player.DeathPenaltyLevel = 0;
                        penaltyCleared = true;
                    }

                    break;
                default:
                    return InventoryProtocol.ConditionRestricted;
            }
        }

        // Mobius destroys the item only when the handler's cast lands; a refused use must not eat the stack.
        if (player.Inventory == null)
            return InventoryProtocol.NotOwned;
        if (!RecordConsumeOne(player, item, item.ItemId, out bool removedEntirely))
            return InventoryProtocol.NotOwned;

        if (hpTotal > 0)
            player.CurHp = Math.Min(player.MaxHp, player.CurHp + hpTotal);
        if (mpTotal > 0)
            player.CurMp = Math.Min(player.MaxMp, player.CurMp + mpTotal);
        if (cpTotal > 0)
            player.CurCp = Math.Min(player.MaxCp, player.CurCp + cpTotal);

        if (grants != null)
        {
            RecordBagChange(
                player,
                LedgerTxKind.Consume,
                LedgerAccount.Of(SystemAccount.Consumed),
                () =>
                {
                    foreach (var (itemId, count) in grants)
                        player.Inventory.Add(itemId, count);
                    return item.ItemId;
                },
                _ => item.ItemId);
        }

        player.ItemReuseUntilMs[item.ItemId] = now + Math.Max(0, use.ReuseDelayMs);

        if (abnormals)
        {
            if (player.Abnormals.Count > 0)
                _byId.Join(player, ActiveSets.WithAbnormals);
            FanoutAbnormal(player);
        }
        if (vitals)
            FanoutVitals(player, PlayerVitalsStatus(player));
        if (penaltyCleared)
        {
            FanoutNetEtcStatus(player);
            SelfUserInfo(player);
            // Clearing the level drops skill 5076 (pAtkSpd/mAtkSpd): the knownlist needs the restored pair (#1230).
            MarkStatsDirty(player);
        }

        if (emptyBox)
            SelfLine(session, FishingProtocol.NothingInside, "There was nothing found inside of that.");
        if (grants != null && use.Effects.Any(e => e.Kind == "restorationRandom"))
        {
            foreach (var (itemId, count) in grants)
            {
                string name = _game.Items.Require(itemId).Name;
                if (count > 1)
                    SelfLine(session, ManorProtocol.ObtainedMany, $"You have obtained {count} {name}.", name, count.ToString());
                else
                    SelfLine(session, ManorProtocol.ObtainedOne, $"You have obtained {name}.", name);
            }
        }

        if (moved && destination is { } loc)
        {
            Relocate(player, loc.X, loc.Y, loc.Z);
            // Mobius teleToLocation ends with a UserInfo so the client's own position and stats settle.
            SelfUserInfo(player);
        }

        if (vitals || moved)
            SaveVitals(session, player);
        SaveInventory(session, player.Inventory);
        ZoneLog.Info($"consumable object={session.ObjectId} item={item.ItemId} removed={removedEntirely} " +
                     $"hp={player.CurHp}/{player.MaxHp} mp={player.CurMp}/{player.MaxMp} moved={moved}");
        return null;
    }

    ItemSkillGroup? RollRestoration(IReadOnlyList<ItemSkillGroup> groups)
    {
        double roll = 100 * _fishingRandom.NextDouble();
        double from = 0;
        foreach (var group in groups)
        {
            if (roll >= from && roll <= from + group.Chance)
                return group;
            from += group.Chance;
        }
        return null;
    }

    /// <summary>
    /// True when the granted item has a template to add.
    /// <para>
    /// The originals themselves leave two ids dangling: Mobius CT0 skill 2217 lists 13099/13100 in its extractable
    /// table but defines neither item, so Mobius would dereference a null template there. They are registered in
    /// <c>data/required-data-registry.json</c> as <c>knownAbsent</c> with that reason; a documented hole is skipped
    /// and named in the log, while any other missing grant throws like every other required item id.
    /// </para>
    /// </summary>
    bool Grantable(int itemId)
    {
        if (_game.Items.TryGet(itemId, out _))
            return true;
        var entry = Fineage.Game.RequiredData.Required.Registry.Get(Fineage.Game.RequiredData.RequiredDataKind.Item);
        if (entry.IsKnownAbsent(itemId.ToString(System.Globalization.CultureInfo.InvariantCulture)))
        {
            ZoneLog.Warn($"item {itemId} is a documented original-data hole; the grant is skipped ({entry.File})");
            return false;
        }
        return true;
    }
}
