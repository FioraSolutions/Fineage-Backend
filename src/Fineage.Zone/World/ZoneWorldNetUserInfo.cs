using Fineage.Game;
using Fineage.Protocol;

namespace Fineage.Zone.World;

/// <summary>
/// Projection of Mobius UserInfo: vitals, base stats, live combat stats from <see cref="PlayerStats"/>,
/// speeds, paperdoll, so the status window and the owner's model match the server.
/// Every self UserInfo refresh goes through <see cref="SelfUserInfo"/>.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>Build the UserInfo for a live player (enter path + fanout).</summary>
    internal bool TryBuildNetUserInfo(ZoneSession session, out UserInfoMsg info)
    {
        if (_byId.TryGetValue(session.ObjectId, out var e) && e.Kind == ZoneEntityKind.Player && e.Inventory != null)
        {
            info = BuildUserInfo(e);
            return true;
        }
        info = null!;
        return false;
    }

    internal UserInfoMsg BuildUserInfo(ZoneEntity e)
    {
        var vitals = BuildUserInfoVitals(e);
        var slots = new PaperdollSlotMsg[InventoryMessages.PaperdollSlotCount];
        if (e.Inventory != null)
        {
            for (int i = 0; i < slots.Length; i++)
            {
                var item = e.Inventory.GetEquipped((PaperdollSlot)i);
                slots[i] = new PaperdollSlotMsg
                {
                    ObjectId = item?.ObjectId ?? 0,
                    ItemId = item?.ItemId ?? 0,
                    EnchantLevel = item?.EnchantLevel ?? 0
                };
            }
        }

        return new UserInfoMsg
        {
            ObjectId = e.ObjectId,
            Name = e.Name,
            ClassId = e.ClassId,
            Race = e.Race,
            Sex = e.Sex,
            X = e.X,
            Y = e.Y,
            Z = e.Z,
            RunSpeed = e.RunSpeed,
            WalkSpeed = e.WalkSpeed,
            Running = e.Running,
            Level = vitals.Level,
            Exp = vitals.Exp,
            Sp = vitals.Sp,
            CurHp = vitals.CurHp,
            MaxHp = vitals.MaxHp,
            CurMp = vitals.CurMp,
            MaxMp = vitals.MaxMp,
            CurCp = vitals.CurCp,
            MaxCp = vitals.MaxCp,
            Str = vitals.Str,
            Dex = vitals.Dex,
            Con = vitals.Con,
            Int = vitals.Int,
            Wit = vitals.Wit,
            Men = vitals.Men,
            PAtk = vitals.PAtk,
            MAtk = vitals.MAtk,
            PDef = vitals.PDef,
            MDef = vitals.MDef,
            PAtkSpd = vitals.PAtkSpd,
            MAtkSpd = vitals.MAtkSpd,
            Accuracy = vitals.Accuracy,
            Evasion = vitals.Evasion,
            CritRate = vitals.CritRate,
            WeaponGradePenalty = e.WeaponGradePenalty,
            ArmorGradePenalty = e.ArmorGradePenalty,
            GradePenalty = Math.Max(e.WeaponGradePenalty, e.ArmorGradePenalty),
            ClanId = e.ClanId,
            CurrentWeight = (int)Math.Clamp(CurrentLoadOf(e), 0, int.MaxValue),
            MaxWeight = MaxLoadOf(e),
            Paperdoll = slots,
            Karma = e.Karma,
            PvpFlag = PvpFlagWire(e),
            PvpKills = e.PvpKills,
            PkKills = e.PkKills,
            Title = e.Title ?? "",
            ClanCrestId = e.ClanCrestId,
            LargeCrestId = e.LargeCrestId,
            AllyId = e.AllyId,
            AllyCrestId = e.AllyCrestId,
            ClanPrivileges = e.ClanPrivileges,
            PledgeClass = e.PledgeClass,
            PledgeType = e.PledgeType,
            ClanLeader = e.ClanLeader,
            Noble = e.Noble,
            Hero = e.Hero,
            BaseClassId = e.BaseClassId,
            ClassIndex = e.ClassIndex,
            Cubics = CubicIdsOf(e),
            Team = e.DuelTeam
        };
    }

    /// <summary>Legacy name used by clan / gear paths; same as <see cref="BuildUserInfo"/>.</summary>
    internal UserInfoMsg NetUserInfo(ZoneEntity e) => BuildUserInfo(e);

    /// <summary>Mobius <c>sendPacket(new UserInfo)</c>: the owner's sheet only, straight to its Net client.</summary>
    void SelfUserInfo(ZoneEntity entity) =>
        NetBridge?.FanoutUserInfo([entity.ObjectId], BuildUserInfo(entity));

    /// <summary>
    /// The PAtkSpd every remote spawn frame (enter burst, knownlist spawn, CharInfo) carries for <paramref name="player"/>,
    /// remembered as what peers now hold. This is the single read of it, so <see cref="SyncPeerAttackSpeed"/> compares
    /// against exactly what was put on the wire.
    /// </summary>
    internal int PeerVisiblePAtkSpd(ZoneEntity player)
    {
        int pAtkSpd = PlayerStats(player).PAtkSpd;
        player.PeerPAtkSpd = pAtkSpd;
        return pAtkSpd;
    }

    /// <summary>
    /// Mobius <c>Creature.broadcastModifiedStats</c> (<c>Creature.java:3780-3830</c>): a recalculated attack speed is
    /// announced to the watchers, not only to the owner. The Fineage wire carries it in the remote spawn row, so the
    /// announcement is a CharInfo, sent only when the value peers hold actually differs (a PDef buff sends nothing).
    /// </summary>
    void SyncPeerAttackSpeed(ZoneEntity player)
    {
        if (player.Kind != ZoneEntityKind.Player || NetBridge == null)
            return;
        if (PlayerStats(player).PAtkSpd != player.PeerPAtkSpd)
            FanoutCharInfoPeers(player);
    }

    /// <summary>
    /// Mobius <c>Player.broadcastCharInfo</c> (<c>Player.java:4194</c>): the public spawn row (<c>CharInfo</c>: paperdoll,
    /// name colours, cubics, attack speed, …) to every other player that knows <paramref name="player"/>. The one place
    /// that collects those watchers; nothing else may rebuild the list by hand.
    /// </summary>
    void FanoutCharInfoPeers(ZoneEntity player)
    {
        if (NetBridge == null)
            return;
        var watchers = NetWatchersOfCharInfo(player);
        if (watchers is { Count: > 0 })
            NetBridge.FanoutCharInfo(watchers, player.ObjectId);
    }

    /// <summary>
    /// Mobius <c>Player.broadcastUserInfo</c> (<c>Player.java:4179-4186</c>): <c>UserInfo</c> to the owner and
    /// <c>CharInfo</c> to the knownlist. Every player-visible state change that Mobius announces this way goes through
    /// here, so owner and watchers cannot drift apart.
    /// </summary>
    void BroadcastUserInfo(ZoneEntity player)
    {
        if (player.Session != null)
            SelfUserInfo(player);
        FanoutCharInfoPeers(player);
    }
}
