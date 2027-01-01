using Fineage.Accounts;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.SevenSigns;

namespace Fineage.Zone.World;

/// <summary>aCis <c>EnterWorld.java</c> burst helpers (FIN-1038 PR A).</summary>
public sealed partial class ZoneWorld
{
    /// <summary>aCis <c>FrequentSkill.THE_VICTOR_OF_WAR</c> / <c>THE_VANQUISHED_OF_WAR</c>.</summary>
    public const int StrifeVictorSkillId = 5074;
    public const int StrifeVanquishedSkillId = 5075;

    /// <summary>
    /// aCis <c>EnterWorld.java</c> lines 169–185: add or remove Seal of Strife passives on the loaded body
    /// before <c>sendSkillList</c>. Applied to <see cref="ZoneEntity.GearSkills"/> so they do not persist.
    /// </summary>
    internal void SyncEnterStrifeGearSkills(ZoneEntity player)
    {
        player.GearSkills.Remove(StrifeVictorSkillId);
        player.GearSkills.Remove(StrifeVanquishedSkillId);
        var effects = _sevenSigns.Engine.Effects();
        if (!effects.SealValidation || effects.StrifeOwner == SevenSignsCabal.None)
            return;
        var cabal = (SevenSignsCabal)_sevenSigns.Engine.PlayerCabal(player.ObjectId);
        if (cabal == SevenSignsCabal.None)
            return;
        int skill = cabal == effects.StrifeOwner ? StrifeVictorSkillId : StrifeVanquishedSkillId;
        player.GearSkills[skill] = 1;
    }

    internal ExStorageMaxCountNetMsg BuildEnterExStorageMaxCount(ZoneEntity player) =>
        BuildExStorageMaxCount(AcisEnterStorageLimits.ForPlayer(player.Race));

    internal static ExStorageMaxCountNetMsg BuildExStorageMaxCount(ExStorageMaxCountLimits limits) =>
        new()
        {
            InventoryLimit = limits.Inventory,
            WarehouseLimit = limits.Warehouse,
            FreightLimit = limits.Freight,
            PrivateSellLimit = limits.PrivateSell,
            PrivateBuyLimit = limits.PrivateBuy,
            DwarfRecipeLimit = limits.DwarfRecipe,
            CommonRecipeLimit = limits.CommonRecipe
        };

    internal int EnterFriendCount(ZoneSession session, ZoneEntity player) =>
        player.Session?.InWorld == true && _byId.ContainsKey(player.ObjectId)
            ? Lists(player).Friends.Count
            : _accounts?.FindById(session.Account, session.ObjectId)?.Friends?.Count ?? 0;

    internal FriendListNetMsg BuildEnterFriendListNet(ZoneSession session, ZoneEntity player) =>
        ToFriendListNet(BuildEnterFriendList(session, player));

    static FriendListNetMsg ToFriendListNet(FriendListMsg list)
    {
        var src = list.Friends ?? [];
        var rows = new FriendRowNet[src.Length];
        for (int i = 0; i < src.Length; i++)
        {
            rows[i] = new FriendRowNet
            {
                ObjectId = src[i].ObjectId,
                Name = src[i].Name ?? "",
                Online = src[i].Online
            };
        }

        return new FriendListNetMsg { Friends = rows };
    }

    internal FriendListMsg BuildEnterFriendList(ZoneSession session, ZoneEntity player)
    {
        if (session.InWorld && _byId.TryGetValue(player.ObjectId, out _))
        {
            var rows = Lists(player).Friends
                .OrderBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase)
                .Select(kv => new FriendRowMsg
                {
                    ObjectId = kv.Key,
                    Name = LiveNameOr(kv.Key, kv.Value),
                    Online = IsOnlinePlayer(kv.Key) ? 1 : 0
                })
                .ToArray();
            return new FriendListMsg { Friends = rows };
        }

        IReadOnlyList<StoredSocial>? fromStore = _accounts?.FindById(session.Account, session.ObjectId)?.Friends;
        if (fromStore is not { Count: > 0 })
            return new FriendListMsg { Friends = [] };

        var storedRows = fromStore
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Select(f => new FriendRowMsg
            {
                ObjectId = f.ObjectId,
                Name = f.Name ?? "",
                Online = IsOnlinePlayer(f.ObjectId) ? 1 : 0
            })
            .ToArray();
        return new FriendListMsg { Friends = storedRows };
    }

    internal bool TryBuildEnterPledgeSkillList(ZoneSession session, out PledgeSkillListNetMsg packet)
    {
        packet = new PledgeSkillListNetMsg { Skills = [] };
        if (_clan.Count == 0)
            return false;
        var clan = ClanOf(session.ObjectId);
        if (clan == null)
            return false;
        var rows = clan.Skills
            .Where(kv => kv.Key > 0 && kv.Value > 0)
            .OrderBy(kv => kv.Key)
            .Select(kv => new PledgeSkillRowNet { SkillId = kv.Key, Level = kv.Value })
            .ToArray();
        packet = new PledgeSkillListNetMsg { Skills = rows };
        return true;
    }
}