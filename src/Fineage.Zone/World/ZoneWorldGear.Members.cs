using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Inventory;

namespace Fineage.Zone.World;

public sealed partial class ZoneWorld
{
    bool PublishGear(
        ZoneSession session,
        ZoneEntity player,
        Dictionary<int, int> before)
    {
        var changed = PaperdollChanges(player.Inventory!, before);
        if (changed.Count == 0)
            return false;

        RefreshGradePenalty(player);
        // Mobius ArmorSetListener / item_skill: temporary skills change → sendSkillList.
        var gearBefore = new Dictionary<int, int>(player.GearSkills);
        RefreshGearSkills(player);
        RefreshPlayerMaxima(player, fanout: true);
        RefreshRunSpeedAndFanout(player);
        // Mobius broadcastUserInfo(self): paperdoll + live P.Atk/M.Atk/speeds, not only vitals.
        if (NetBridge != null)
            SelfUserInfo(player);
        // InventoryUpdate is published by SaveInventory / FlushDirtyInventories after the bag write commits.
        if (NetBridge != null && !SkillMapsEqual(gearBefore, player.GearSkills))
        {
            NetBridge.FanoutSkillList(
                [session.ObjectId],
                Fineage.Zone.Net.NetEnterWorldProjector.BuildSkills(player, NowUnixMs()));
        }
        // Mobius broadcastUserInfo: peers get a fresh CharInfo (Net EntitySpawn with paperdoll) after gear changes.
        // The speed pair is already marked by RefreshGearSkills above (#1230 single path) — a weapon swap's
        // PAtkSpd/MAtkSpd goes out as StatusUpdate, not by rebuilding the pawn for the speed.
        FanoutCharInfoPeers(player);

        return true;
    }

    static bool SkillMapsEqual(IReadOnlyDictionary<int, int> a, IReadOnlyDictionary<int, int> b)
    {
        if (a.Count != b.Count)
            return false;
        foreach (var (id, level) in a)
        {
            if (!b.TryGetValue(id, out int other) || other != level)
                return false;
        }
        return true;
    }

    static Dictionary<int, int> PaperdollSnapshot(PlayerInventory inventory)
    {
        var slots = new Dictionary<int, int>(inventory.Items.Count);
        foreach (var item in inventory.Items)
            slots.Add(item.ObjectId, item.EquippedSlot is { } slot ? (int)slot : -1);
        return slots;
    }

    static List<ItemInstance> PaperdollChanges(PlayerInventory inventory, Dictionary<int, int> before)
    {
        var changed = new List<ItemInstance>();
        foreach (var item in inventory.Items)
        {
            int slot = item.EquippedSlot is { } worn ? (int)worn : -1;
            if (!before.TryGetValue(item.ObjectId, out int prior) || prior != slot)
                changed.Add(item);
        }

        changed.Sort(static (a, b) => a.ObjectId.CompareTo(b.ObjectId));
        return changed;
    }

    /// <summary>
    /// Clan, hero, castle, and PvP standing used by equip conditions.
    /// Defaults are an ordinary character: not a hero, not in a clan, not PvP flagged.
    /// </summary>
    public bool TrySetEquipStanding(int objectId, PlayerEquipStanding standing)
    {
        ArgumentNullException.ThrowIfNull(standing);
        using (_affinity.Step())
        {
            if (!_byId.TryGetValue(objectId, out var entity) || entity.Kind != ZoneEntityKind.Player)
                return false;
            entity.Hero = standing.Hero;
            entity.InClan = standing.InClan;
            entity.ClanLeader = standing.ClanLeader;
            entity.PledgeClass = standing.PledgeClass;
            entity.CastleId = standing.CastleId;
            entity.HideoutId = standing.HideoutId;
            entity.PvpFlagged = standing.PvpFlagged;
            entity.PkKills = standing.PkKills;
            entity.ExpertiseBonus = standing.ExpertiseBonus;
            RefreshGradePenalty(entity);
            return true;
        }
    }

    void RefreshGradePenalty(ZoneEntity player)
    {
        if (player.Inventory == null)
            return;
        bool weaponBefore = player.WeaponGradePenalty > 0;
        var penalty = GradePenalty.Compute(
            player.Inventory.Items,
            Expertise.IndexFor(player.Level, player.KnownSkills),
            player.ExpertiseBonus,
            _expertisePenalty);
        bool changed = penalty.Weapon != player.WeaponGradePenalty || penalty.Armor != player.ArmorGradePenalty;
        player.WeaponGradePenalty = penalty.Weapon;
        player.ArmorGradePenalty = penalty.Armor;
        player.GradePenaltyLevel = penalty.SkillLevel;
        // aCis refreshExpertisePenalty ends with EtcStatusUpdate; weapon SA is stripped/restored on the right hand.
        if (!changed)
            return;

        FanoutNetEtcStatus(player);
        bool weaponAfter = player.WeaponGradePenalty > 0;
        if (weaponBefore != weaponAfter)
        {
            var gearBefore = new Dictionary<int, int>(player.GearSkills);
            RefreshGearSkills(player);
            if (NetBridge != null && player.Session is { InWorld: true }
                && !SkillMapsEqual(gearBefore, player.GearSkills))
            {
                NetBridge.FanoutSkillList(
                    [player.Session.ObjectId],
                    Fineage.Zone.Net.NetEnterWorldProjector.BuildSkills(player, NowUnixMs()));
            }
        }
        else
            MarkStatsDirty(player);
    }

    static string? Restriction(ZoneEntity player, ItemInstance item)
    {
        var deny = item.Template.Equip?.Deny(Actor(player));
        return deny == null ? null : EquipDenyCode(deny.Value);
    }

    static EquipActor Actor(ZoneEntity player) => new(
        player.ClassId,
        player.Race,
        player.Sex,
        player.Level,
        player.Hero,
        player.InClan,
        player.ClanLeader,
        player.PledgeClass,
        player.CastleId,
        player.HideoutId,
        player.PvpFlagged,
        player.PkKills);

    static string EquipDenyCode(EquipDeny deny) => deny switch
    {
        EquipDeny.Class => InventoryProtocol.ClassRestricted,
        EquipDeny.Race => InventoryProtocol.RaceRestricted,
        EquipDeny.Sex => InventoryProtocol.SexRestricted,
        EquipDeny.Hero => InventoryProtocol.HeroRestricted,
        EquipDeny.ClanLeader => InventoryProtocol.ClanLeaderRestricted,
        EquipDeny.Pledge => InventoryProtocol.PledgeRestricted,
        EquipDeny.Pvp => InventoryProtocol.PvpRestricted,
        EquipDeny.Level => InventoryProtocol.LevelRestricted,
        EquipDeny.Castle => InventoryProtocol.CastleRestricted,
        EquipDeny.ClanHall => InventoryProtocol.ClanHallRestricted,
        EquipDeny.Pk => InventoryProtocol.PkRestricted,
        EquipDeny.Grade => InventoryProtocol.GradeRestricted,
        EquipDeny.Condition => InventoryProtocol.ConditionRestricted,
        _ => InventoryProtocol.ConditionRestricted
    };
}
