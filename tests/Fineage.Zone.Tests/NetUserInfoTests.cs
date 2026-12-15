using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Net UserInfo (Mobius status window sheet + paperdoll) and remote CharInfo paperdoll.</summary>
[Trait("Category", "Integration")]
public sealed class NetUserInfoTests
{
    [Fact]
    public void UserInfo_codec_roundtrips_every_field()
    {
        var msg = new UserInfoNetMsg
        {
            EntityValue = 77,
            EntityGeneration = 1,
            Name = "Elf",
            ClassId = 25,
            Race = 1,
            Sex = 1,
            X = 1,
            Y = -2,
            Z = 3,
            RunSpeed = 126,
            WalkSpeed = 88,
            Running = false,
            Level = 7,
            Exp = 1234567890123,
            Sp = 9,
            CurHp = 10,
            MaxHp = 11,
            CurMp = 12,
            MaxMp = 13,
            CurCp = 14,
            MaxCp = 15,
            Str = 21,
            Dex = 24,
            Con = 25,
            Int = 37,
            Wit = 23,
            Men = 40,
            PAtk = 5,
            MAtk = 6,
            PDef = 50,
            MDef = 41,
            PAtkSpd = 300,
            MAtkSpd = 333,
            Accuracy = 30,
            Evasion = 31,
            CritRate = 44,
            WeaponGradePenalty = 1,
            ArmorGradePenalty = 2,
            ClanId = 3,
            CurrentWeight = 12_345,
            MaxWeight = 67_620,
            Paperdoll = [new PaperdollSlotNet(), new PaperdollSlotNet { ObjectId = 100, ItemId = 177, EnchantLevel = 3 }]
        };
        var back = NetCodec.DecodeUserInfo(NetCodec.EncodeUserInfo(msg));
        Assert.Equivalent(msg, back, strict: true);
    }

    /// <summary>Block C spawn tail with an empty title: u16 length + clan, crest, ally, ally crest, large crest, pledge class.</summary>
    // Clan badges (title + 6 ints) and the F1 weapon-enchant int after them.
    const int ClanSpawnTail = 2 + 6 * 4 + 4 + 2 + 1 + 4 + 2 + 1 + 8; // clan tail, weapon glow, noble/hero, summon kind + owner, empty cubics, team, rhand/lhand

    [Fact]
    public void EntitySpawn_paperdoll_round_trips_and_a_frame_cut_before_it_is_rejected()
    {
        var spawn = new EntitySpawnMsg { EntityValue = 5, EntityGeneration = 1, Kind = EntityKindNet.Player, Name = "P", Paperdoll = [0, 1101, 177] };
        byte[] wire = NetCodec.EncodeEntitySpawn(spawn);
        Assert.Equal(new[] { 0, 1101, 177 }, NetCodec.DecodeEntitySpawn(wire).Paperdoll);

        // The hand/speed tail after the paperdoll is mandatory (#1291): a frame that stops before the
        // paperdoll cannot be told apart from one whose rhand bytes are the missing field, so it is
        // rejected with the packet name instead of being decoded with every later field shifted.
        // Bytes after the paperdoll: Dead + Level + MaxHp + PAtkSpd + Karma + PvpFlag + CurHp + clan tail.
        int tailBytes = 1 + 4 + 4 + 4 + 4 + 1 + 4 + ClanSpawnTail;
        var ex = Assert.Throws<InvalidOperationException>(() => NetCodec.DecodeEntitySpawn(wire.AsSpan(0, wire.Length - tailBytes)));
        Assert.Contains("EntitySpawn", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void EntitySpawn_cur_hp_round_trips_and_a_frame_cut_before_it_is_rejected()
    {
        var spawn = new EntitySpawnMsg
        {
            EntityValue = 9,
            EntityGeneration = 1,
            Kind = EntityKindNet.Npc,
            Name = "Wolf",
            MaxHp = 400,
            CurHp = 120,
            Dead = false
        };
        var decoded = NetCodec.DecodeEntitySpawn(NetCodec.EncodeEntitySpawn(spawn));
        Assert.Equal(400, decoded.MaxHp);
        Assert.Equal(120, decoded.CurHp);

        // Same rule for CurHp: it is inside the mandatory tail block, so a frame that stops before it is
        // rejected rather than decoded with a shifted hand/speed tail (#1291).
        byte[] wire = NetCodec.EncodeEntitySpawn(spawn);
        var ex = Assert.Throws<InvalidOperationException>(
            () => NetCodec.DecodeEntitySpawn(wire.AsSpan(0, wire.Length - 4 - ClanSpawnTail)));
        Assert.Contains("EntitySpawn", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Elf_mage_enter_sheet_has_live_combat_stats_and_dressed_paperdoll()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, elf) = await kit.EnterAsync(classId: 25, race: 1);
        Assert.True(kit.World.TryBuildNetUserInfo(session, out var info));

        var stats = kit.World.PlayerStats(elf);
        Assert.Equal(stats.PAtk, info.PAtk);
        Assert.Equal(stats.MAtk, info.MAtk);
        Assert.Equal(stats.PDef, info.PDef);
        Assert.Equal(stats.MDef, info.MDef);
        Assert.Equal(stats.PAtkSpd, info.PAtkSpd);
        Assert.Equal(stats.MAtkSpd, info.MAtkSpd);
        Assert.Equal(stats.Accuracy, info.Accuracy);
        Assert.Equal(stats.Evasion, info.Evasion);
        Assert.Equal(stats.CritRate, info.CritRate);
        Assert.True(info.MaxWeight > 0, "CON-derived MaxLoad must be on UserInfo for the status gauge");
        Assert.True(info.CurrentWeight >= 0);
        Assert.Equal((int)elf.Inventory!.TotalWeight, info.CurrentWeight);
        Assert.True(info.PAtk > 0 && info.MAtk > 0 && info.PDef > 0 && info.MDef > 0 && info.PAtkSpd > 0);
        Assert.True(info.Int > 0 && info.Men > 0, "Elven Mystic base INT/MEN");
        Assert.Equal(1, info.Race);
        Assert.Equal(25, info.ClassId);
        Assert.Equal(elf.MaxHp, info.MaxHp);

        // Starter kit is equipped: paperdoll carries the same equipped rows as the inventory.
        Assert.Equal(InventoryMessages.PaperdollSlotCount, info.Paperdoll.Length);
        var equipped = elf.Inventory!.Items.Where(i => i.EquippedSlot != null).ToList();
        Assert.NotEmpty(equipped);
        foreach (var item in equipped)
        {
            var slot = info.Paperdoll[(int)item.EquippedSlot!.Value];
            Assert.Equal(item.ObjectId, slot.ObjectId);
            Assert.Equal(item.ItemId, slot.ItemId);
        }
        Assert.NotEqual(0, info.Paperdoll[7].ItemId); // right hand: starter staff/weapon

        // Remote presence (Mobius CharInfo) also carries the paperdoll ids.
        var remote = NetEnterWorldProjector.BuildRemoteSpawn(elf, EntityId.FromObjectId(elf.ObjectId, 1));
        Assert.Equal(InventoryMessages.ItemIds(elf.Inventory), remote.Paperdoll);
    }

    [Fact]
    public async Task Unequip_sends_net_userinfo_with_lower_pdef_and_charinfo_to_peer()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, elf) = await kit.EnterAsync();
        var (_, peer) = await kit.EnterAsync(x: NetTestKit.ElfX + 100);
        Assert.Contains(peer.ObjectId, elf.Knownlist);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;

        Assert.True(kit.World.TryBuildNetUserInfo(session, out var before));
        var armor = elf.Inventory!.Items.First(i => i.EquippedSlot != null && (int)i.EquippedSlot.Value != 7);
        int slot = (int)armor.EquippedSlot!.Value;
        Assert.Null(await kit.World.TryUnequipItemAsync(session, slot, CancellationToken.None));

        var infos = rec.Of(nameof(IWorldEventPublisher.FanoutUserInfo));
        // PublishGear sends UserInfo for the paperdoll/stats sheet; SaveInventory then refreshes
        // CurrWeight/MaxWeight on the same path — take the latest sheet.
        Assert.NotEmpty(infos);
        var last = infos[^1];
        Assert.Equal([elf.ObjectId], (IReadOnlyList<int>)last[0]!);
        var after = (Fineage.Protocol.UserInfoMsg)last[1]!;
        Assert.Equal(0, after.Paperdoll[slot].ItemId);
        Assert.True(after.PDef < before.PDef, $"pdef {before.PDef} -> {after.PDef}");
        Assert.True(after.MaxWeight > 0);

        var charInfos = rec.Of(nameof(IWorldEventPublisher.FanoutCharInfo));
        Assert.Single(charInfos);
        Assert.Contains(peer.ObjectId, (IReadOnlyList<int>)charInfos[0][0]!);
        Assert.Equal(elf.ObjectId, (int)charInfos[0][1]!);
    }
}
