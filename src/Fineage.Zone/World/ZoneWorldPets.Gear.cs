using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Accounts;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;

namespace Fineage.Zone.World;

partial class ZoneWorld
{
    PetGearCatalog? _petGearCatalog;

    PetGearCatalog PetGear => _petGearCatalog ??= PetGearCatalog.LoadDefault(_game.Items);

    /// <summary>Restore pet bag rows; equipped rows are validated against <paramref name="npcId"/> (Mobius categoryType).</summary>
    void RestorePetBag(PetState pet, int npcId, IReadOnlyList<StoredItem> rows)
    {
        var bag = pet.Inventory;
        foreach (var row in rows)
        {
            if (row.Count < 1 || row.ObjectId <= 0 || bag.Find(row.ObjectId) != null)
                continue;
            if (!_game.Items.TryGet(row.ItemId, out _))
                throw new InvalidOperationException(
                    $"pet bag restore control={pet.ControlObjectId} npc={npcId}: missing item template {row.ItemId} object={row.ObjectId}");
            bag.AddRestored(row.ObjectId, row.ItemId, row.Count, row.EnchantLevel);
        }

        foreach (var row in rows)
        {
            if (row.EquippedSlot < 0 || row.Count < 1)
                continue;
            var item = bag.Find(row.ObjectId);
            if (item == null)
                continue;
            if (!PetGearItemAllowed(npcId, item, out string? reason))
            {
                ZoneLog.Error(
                    $"[pet-gear] control={pet.ControlObjectId} npc={npcId}: refused restore equip item={item.ItemId} object={item.ObjectId}: {reason}");
                continue;
            }
            try
            {
                bag.Equip(item);
            }
            catch (Exception ex)
            {
                ZoneLog.Error(
                    $"[pet-gear] control={pet.ControlObjectId} npc={npcId}: equip item={item.ItemId} object={item.ObjectId} failed: {ex.Message}");
            }
        }
    }

    bool PetGearItemAllowed(int npcId, ItemInstance item, out string? reason)
    {
        reason = null;
        if (!item.Template.ForNpc)
        {
            reason = "not for_npc";
            return false;
        }
        if (!item.Template.Equippable)
        {
            reason = "not equippable";
            return false;
        }
        if (!PetGear.NpcMayEquip(item.ItemId, npcId))
        {
            if (PetGear.TryCategory(item.ItemId, out _))
                reason = "wrong pet category";
            else
                reason = "no Mobius pet gear category (monster-only for_npc)";
            return false;
        }
        return true;
    }

    /// <summary>
    /// Mobius <c>RequestPetUseItem</c> on gear: toggle equip. Stats are rebuilt inside <see cref="ApplyPetLevel"/>.
    /// </summary>
    /// <returns>True when this was a pet-gear use attempt (allowed or refused). <paramref name="changed"/> when equip toggled.</returns>
    bool TryTogglePetGear(ZoneSession session, ZoneEntity s, PetState pet, ItemInstance item, out bool changed)
    {
        changed = false;
        if (!item.Template.ForNpc || !item.Template.Equippable)
            return false;
        if (!PetGearItemAllowed(s.NpcId, item, out string? reason))
        {
            string name = ItemName(session.Language, item.ItemId);
            if (reason == "wrong pet category")
                SelfLine(session, SysMsgPetCannotUseItem, "This pet cannot use this item.");
            else
                SelfLine(session, SysMsgUnsuitableTerms, $"{name} cannot be used due to unsuitable terms.", name);
            return true;
        }

        if (item.IsEquipped)
            pet.Inventory.Unequip(item);
        else
            pet.Inventory.Equip(item);
        changed = true;
        ReapplyPetCombatStats(s, pet);
        return true;
    }

    void ReapplyPetCombatStats(ZoneEntity s, PetState pet)
    {
        int hp = s.CurHp, mp = s.CurMp;
        bool dead = s.Dead || hp <= 0;
        _summonTemplates ??= NpcCatalog.LoadDefault();
        ApplyPetLevel(s, pet, _summonTemplates.Get(s.NpcId), s.Level, refillVitals: false);
        if (!dead)
        {
            s.CurHp = Math.Min(Math.Max(hp, 1), s.MaxHp);
            s.CurMp = Math.Min(mp, s.MaxMp);
        }
    }

    /// <summary>
    /// From level base stats on <paramref name="s"/>, add equipped <c>for_npc</c> bonuses and weapon overrides
    /// (Mobius <c>FuncPAtk</c> add / weapon sets pAtkSpd).
    /// </summary>
    void ApplyEquippedPetGear(ZoneEntity s, PetState pet, NpcTemplate npc)
    {
        s.PAtkSpd = npc.AttackSpeed > 0 ? npc.AttackSpeed : ZoneCombat.DefaultNpcPAtkSpd;
        s.AttackRange = npc.AttackRange > 0 ? npc.AttackRange : 40;
        s.BaseCritical = npc.Critical;
        s.RandomDamage = npc.RandomDamage > 0 ? npc.RandomDamage : ZoneCombat.DefaultPlayerRandomDamage;

        ItemInstance? weapon = null;
        foreach (var item in pet.Inventory.Items)
        {
            if (!item.IsEquipped)
                continue;
            var t = item.Template;
            s.PAtk += t.PAtk;
            s.MAtk += t.MAtk;
            s.PDef += t.PDef;
            s.MDef += t.MDef;
            if (t.MaxHp != 0)
                s.MaxHp = Math.Max(1, s.MaxHp + t.MaxHp);
            if (t.MaxMp != 0)
                s.MaxMp = Math.Max(1, s.MaxMp + t.MaxMp);
            if (item.EquippedSlot == PaperdollSlot.RHand || t.BodySlot is BodySlot.RightHand or BodySlot.LrHand)
                weapon = item;
        }

        if (weapon != null)
        {
            var wt = weapon.Template;
            if (wt.PAtkSpd > 0)
                s.PAtkSpd = wt.PAtkSpd;
            if (wt.AttackRange > 0)
                s.AttackRange = wt.AttackRange;
            if (wt.CritRate > 0)
                s.BaseCritical = wt.CritRate;
            if (wt.RandomDamage > 0)
                s.RandomDamage = wt.RandomDamage;
        }
    }

}