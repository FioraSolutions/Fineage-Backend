using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Services;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Npcs;
using Fineage.Zone.World;
using System.Globalization;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Pet gear equip (#3003): stats recompute, persistence fields, Mobius item oracle (items.json + npc fold).</summary>
[Trait("Category", "Integration")]
public sealed class NetPetEquipTests
{
    const int WolfCollar = 2375, Wolf = 12077, IronCanine = 2505, ShiningCanine = 3439, WolfArmor = 2506, HatchlingChest = 3913;
    const int WindFlute = 3500, WindHatchling = 12311, StriderBugle = 4422, WindStrider = 12526, StriderChest = 5170;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static (WorldBench Bench, MutableClock Clock) Open() =>
        (new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000),
            geo: Fineage.Zone.Geo.GeoEngine.Empty), new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) });

    static async Task<BenchPlayer> OwnerAsync(WorldBench bench, string name, params StoredItem[] extra)
    {
        var all = new List<StoredItem> { new(57, 1000, -1), new(WolfCollar, 1, -1) };
        all.AddRange(extra);
        return await bench.EnterAsync(name.ToLowerInvariant(), name, [.. all], level: 20, x: X, y: Y, z: Z);
    }

    static int CollarObjectId(BenchPlayer owner) =>
        owner.Inventory.Items.Single(i => i.ItemId == WolfCollar).ObjectId;

    static async Task<ZoneEntity> SummonWolfAsync(WorldBench bench, BenchPlayer owner)
    {
        owner.Player.CastingUntilMs = 0;
        owner.Player.CombatUntilUnixMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, CollarObjectId(owner), Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        return bench.World.SummonOfOnStep(owner.Player)!;
    }

    static Task<string?> UsePetItem(WorldBench bench, BenchPlayer owner, int objectId) =>
        bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.UseItem, ItemObjectId = objectId }, Ct);

    static Task<string?> TakeFromPet(WorldBench bench, BenchPlayer owner, int objectId, int count = 1) =>
        bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.TakeItem, ItemObjectId = objectId, Count = count }, Ct);

    static async Task GiveToPetAsync(WorldBench bench, BenchPlayer owner, int itemId, int count = 1)
    {
        var piece = owner.Inventory.Items.Single(i => i.ItemId == itemId);
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.GiveItem, ItemObjectId = piece.ObjectId, Count = count }, Ct));
    }

    static async Task<ZoneEntity> SummonWolfWithBagAsync(WorldBench bench, BenchPlayer owner, params int[] itemIds)
    {
        var wolf = await SummonWolfAsync(bench, owner);
        foreach (int itemId in itemIds)
            await GiveToPetAsync(bench, owner, itemId);
        return wolf;
    }

    /// <summary>Mobius fold at wolf template level 15 (npcs.json + pets.json level row), without calling zone code.</summary>
    static (double PAtk, double PDef, double MAtk, double MDef, int MaxHp, int PAtkSpd, int Crit) Wolf15BaseOracle()
    {
        var npc = NpcCatalog.LoadDefault().Get(Wolf);
        var template = PetCatalog.LoadDefault().ByItem(WolfCollar)!;
        int level = 15;
        var at = template.At(level);
        var baseRow = template.At(npc.Level);
        double m = (level + 89) / 100d;
        double m0 = (npc.Level + 89) / 100d;
        static double Scale(double t, double now, double then, double mod) =>
            then > 0 && now > 0 ? t * now / then * mod : t;
        int maxHp = Math.Max(1, (int)Math.Round(Scale(npc.Hp, at.Hp, baseRow.Hp, 1)));
        return (
            Scale(npc.PAtk, at.PAtk, baseRow.PAtk, m / m0),
            Scale(npc.PDef, at.PDef, baseRow.PDef, m / m0),
            Scale(npc.MAtk, at.MAtk, baseRow.MAtk, m * m / (m0 * m0)),
            Scale(npc.MDef, at.MDef, baseRow.MDef, m / m0),
            maxHp,
            npc.AttackSpeed > 0 ? npc.AttackSpeed : 253,
            npc.Critical);
    }

    static SummonInfoNetMsg LastSummonInfo(WorldBench bench) =>
        (SummonInfoNetMsg)bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSummonInfo)).Last()[1]!;

    static async Task<ZoneEntity> SummonWithCollarAsync(WorldBench bench, BenchPlayer owner, int collarItemId)
    {
        owner.Player.CastingUntilMs = 0;
        owner.Player.CombatUntilUnixMs = 0;
        int collarOid = owner.Inventory.Items.Single(i => i.ItemId == collarItemId).ObjectId;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, collarOid, Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        return bench.World.SummonOfOnStep(owner.Player)!;
    }

    static int LastSysMsgId(WorldBench bench) =>
        ((SystemMessageMsg)bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Last()[1]!).Id;

    [Fact]
    public async Task Wolf_equips_iron_canine_and_leather_armor_with_mobius_stat_deltas()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Gear",
            new StoredItem(IronCanine, 1, -1, 0, 880_001), new StoredItem(WolfArmor, 1, -1, 0, 880_002));
        var wolf = await SummonWolfWithBagAsync(bench, owner, IronCanine, WolfArmor);
        var oracle = Wolf15BaseOracle();
        Assert.Equal(oracle.MaxHp, wolf.MaxHp);

        int weaponOid = wolf.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine).ObjectId;
        int armorOid = wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == WolfArmor).ObjectId;
        Assert.Null(await UsePetItem(bench, owner, weaponOid));
        Assert.Null(await UsePetItem(bench, owner, armorOid));

        var info = LastSummonInfo(bench);
        Assert.Equal((int)Math.Round(oracle.PAtk + 4), info.PAtk);
        Assert.Equal((int)Math.Round(oracle.PDef + 9), info.PDef);
        Assert.Equal((int)Math.Round(oracle.MAtk + 5), info.MAtk);
        Assert.Equal((int)Math.Round(oracle.MDef + 14), info.MDef);
        Assert.Equal(277, info.PAtkSpd);
        Assert.Equal(8, wolf.BaseCritical);

        Assert.Null(await UsePetItem(bench, owner, weaponOid));
        Assert.Null(await UsePetItem(bench, owner, armorOid));
        info = LastSummonInfo(bench);
        Assert.Equal((int)Math.Round(oracle.PAtk), info.PAtk);
        Assert.Equal((int)Math.Round(oracle.PDef), info.PDef);
        Assert.Equal(oracle.PAtkSpd, info.PAtkSpd);
    }

    [Fact]
    public async Task Ten_equip_cycles_restore_baseline_stats()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Cycle", new StoredItem(IronCanine, 1, -1, 0, 880_011));
        var wolf = await SummonWolfWithBagAsync(bench, owner, IronCanine);
        var oracle = Wolf15BaseOracle();
        int oid = wolf.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine).ObjectId;
        for (int i = 0; i < 10; i++)
        {
            Assert.Null(await UsePetItem(bench, owner, oid));
            Assert.Null(await UsePetItem(bench, owner, oid));
        }
        var info = LastSummonInfo(bench);
        Assert.Equal((int)Math.Round(oracle.PAtk), info.PAtk);
        Assert.Equal(oracle.PAtkSpd, info.PAtkSpd);
        Assert.False(wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == IronCanine).IsEquipped);
    }

    [Fact]
    public async Task Level_up_with_gear_keeps_mobius_bonuses()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Level",
            new StoredItem(IronCanine, 1, -1, 0, 880_021), new StoredItem(WolfArmor, 1, -1, 0, 880_022));
        var wolf = await SummonWolfWithBagAsync(bench, owner, IronCanine, WolfArmor);
        int weaponOid = wolf.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine).ObjectId;
        int armorOid = wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == WolfArmor).ObjectId;
        Assert.Null(await UsePetItem(bench, owner, weaponOid));
        Assert.Null(await UsePetItem(bench, owner, armorOid));

        long need = bench.World.Pets.ByItem(WolfCollar)!.ExpForLevel(16) - wolf.Summon.Pet.Exp;
        bench.World.AddPetExp(owner.Player, need + 1);
        Assert.Equal(16, wolf.Level);
        var npc = NpcCatalog.LoadDefault().Get(Wolf);
        var template = PetCatalog.LoadDefault().ByItem(WolfCollar)!;
        int level = 16;
        var at = template.At(level);
        var baseRow = template.At(npc.Level);
        double m = (level + 89) / 100d;
        double m0 = (npc.Level + 89) / 100d;
        static double Scale(double t, double now, double then, double mod) =>
            then > 0 && now > 0 ? t * now / then * mod : t;
        var info = LastSummonInfo(bench);
        Assert.Equal((int)Math.Round(Scale(npc.PAtk, at.PAtk, baseRow.PAtk, m / m0) + 4), info.PAtk);
        Assert.Equal((int)Math.Round(Scale(npc.PDef, at.PDef, baseRow.PDef, m / m0) + 9), info.PDef);
        Assert.Equal((int)Math.Round(Scale(npc.MAtk, at.MAtk, baseRow.MAtk, m * m / (m0 * m0)) + 5), info.MAtk);
        Assert.Equal((int)Math.Round(Scale(npc.MDef, at.MDef, baseRow.MDef, m / m0) + 14), info.MDef);
        Assert.Equal(wolf.MaxHp, wolf.CurHp);
        Assert.Equal(wolf.MaxMp, wolf.CurMp);
        Assert.Equal(277, info.PAtkSpd);
    }

    [Fact]
    public async Task Wrong_pet_type_and_dead_pet_refuse_gear_without_mutation()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Refuse",
            new StoredItem(HatchlingChest, 1, -1, 0, 880_031));
        var wolf = await SummonWolfWithBagAsync(bench, owner, HatchlingChest);
        int oid = wolf.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == HatchlingChest).ObjectId;
        double pAtkBefore = wolf.PAtk;
        Assert.Null(await UsePetItem(bench, owner, oid));
        Assert.Equal(ZoneWorld.SysMsgPetCannotUseItem, LastSysMsgId(bench));
        Assert.False(wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == HatchlingChest).IsEquipped);
        Assert.Equal(pAtkBefore, wolf.PAtk);

        bench.World.KillSummon(wolf);
        Assert.True(wolf.Dead);
        Assert.Null(await UsePetItem(bench, owner, oid));
        Assert.False(wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == HatchlingChest).IsEquipped);
    }

    [Fact]
    public async Task Take_equipped_gear_leaves_one_copy_on_owner()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Take",
            new StoredItem(IronCanine, 1, -1, 0, 880_041));
        var wolf = await SummonWolfWithBagAsync(bench, owner, IronCanine);
        var item = wolf.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine);
        Assert.Null(await UsePetItem(bench, owner, item.ObjectId));
        Assert.True(item.IsEquipped);
        int ownerItemsBefore = owner.Inventory.Items.Count;
        Assert.Null(await TakeFromPet(bench, owner, item.ObjectId));
        Assert.Equal(ownerItemsBefore + 1, owner.Inventory.Items.Count);
        Assert.Equal(1, owner.Inventory.Items.Count(i => i.ItemId == IronCanine && !i.IsEquipped));
        Assert.Equal(0, wolf.Summon.Pet.Inventory.CountOf(IronCanine));
        var oracle = Wolf15BaseOracle();
        Assert.Equal((int)Math.Round(oracle.PAtk), LastSummonInfo(bench).PAtk);
    }

    [Fact]
    public async Task Unsummon_and_resummon_restores_equipped_gear_and_stats()
    {
        var (bench, clock) = Open();
        var owner = await OwnerAsync(bench, "Persist",
            new StoredItem(IronCanine, 1, -1, 0, 880_051));
        var wolf = await SummonWolfWithBagAsync(bench, owner, IronCanine);
        var item = wolf.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine);
        Assert.Null(await UsePetItem(bench, owner, item.ObjectId));
        int collar = CollarObjectId(owner);
        wolf.Summon.Pet.Fed = 900;
        owner.Player.CombatUntilUnixMs = 0;
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.Unsummon }, Ct));

        var row = bench.Store.FindPet(collar);
        Assert.NotNull(row);
        var saved = Assert.Single(row!.Items, i => i.ItemId == IronCanine);
        Assert.Equal((int)Fineage.Game.PaperdollSlot.RHand, saved.EquippedSlot);

        var again = await SummonWolfAsync(bench, owner);
        var restored = again.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine);
        Assert.True(restored.IsEquipped);
        Assert.Equal(277, LastSummonInfo(bench).PAtkSpd);
        _ = clock;
    }

    [Fact]
    public async Task Toggle_use_item_on_gear_equips_then_unequips()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Double", new StoredItem(IronCanine, 1, -1, 0, 880_061));
        var wolf = await SummonWolfWithBagAsync(bench, owner, IronCanine);
        int oid = wolf.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine).ObjectId;
        Assert.Null(await UsePetItem(bench, owner, oid));
        Assert.Null(await UsePetItem(bench, owner, oid));
        Assert.False(wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == IronCanine).IsEquipped);
        Assert.Null(await UsePetItem(bench, owner, oid));
        Assert.Null(await UsePetItem(bench, owner, oid));
        Assert.False(wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == IronCanine).IsEquipped);
    }

    [Fact]
    public async Task Unequipped_wolf_matches_level_oracle_without_gear()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Base");
        var wolf = await SummonWolfAsync(bench, owner);
        var oracle = Wolf15BaseOracle();
        var info = LastSummonInfo(bench);
        Assert.Equal((int)Math.Round(oracle.PAtk), info.PAtk);
        Assert.Equal((int)Math.Round(oracle.PDef), info.PDef);
        Assert.Equal((int)Math.Round(oracle.MAtk), info.MAtk);
        Assert.Equal((int)Math.Round(oracle.MDef), info.MDef);
        Assert.Equal(oracle.MaxHp, wolf.MaxHp);
        Assert.Equal(oracle.PAtkSpd, info.PAtkSpd);
        Assert.Equal(oracle.Crit, wolf.BaseCritical);
    }

    [Fact]
    public async Task Strider_equips_strider_gear_and_refuses_hatchling_gear()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Strider",
            new StoredItem(StriderBugle, 1, -1, 55),
            new StoredItem(StriderChest, 1, -1, 0, 880_101),
            new StoredItem(HatchlingChest, 1, -1, 0, 880_102));
        var strider = await SummonWithCollarAsync(bench, owner, StriderBugle);
        Assert.Equal(WindStrider, strider.NpcId);
        await GiveToPetAsync(bench, owner, StriderChest);
        await GiveToPetAsync(bench, owner, HatchlingChest);
        int striderOid = strider.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == StriderChest).ObjectId;
        int hatchOid = strider.Summon.Pet.Inventory.Items.Single(i => i.ItemId == HatchlingChest).ObjectId;
        Assert.Null(await UsePetItem(bench, owner, striderOid));
        Assert.True(strider.Summon.Pet.Inventory.Items.Single(i => i.ItemId == StriderChest).IsEquipped);
        Assert.Null(await UsePetItem(bench, owner, hatchOid));
        Assert.Equal(ZoneWorld.SysMsgPetCannotUseItem, LastSysMsgId(bench));
        Assert.False(strider.Summon.Pet.Inventory.Items.Single(i => i.ItemId == HatchlingChest).IsEquipped);
    }

    [Fact]
    public async Task Hatchling_equips_hatchling_gear_and_refuses_strider_gear()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Hatch",
            new StoredItem(WindFlute, 1, -1),
            new StoredItem(HatchlingChest, 1, -1, 0, 880_111),
            new StoredItem(StriderChest, 1, -1, 0, 880_112));
        var hatch = await SummonWithCollarAsync(bench, owner, WindFlute);
        Assert.Equal(WindHatchling, hatch.NpcId);
        await GiveToPetAsync(bench, owner, HatchlingChest);
        await GiveToPetAsync(bench, owner, StriderChest);
        int hatchOid = hatch.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == HatchlingChest).ObjectId;
        int striderOid = hatch.Summon.Pet.Inventory.Items.Single(i => i.ItemId == StriderChest).ObjectId;
        Assert.Null(await UsePetItem(bench, owner, hatchOid));
        Assert.True(hatch.Summon.Pet.Inventory.Items.Single(i => i.ItemId == HatchlingChest).IsEquipped);
        Assert.Null(await UsePetItem(bench, owner, striderOid));
        Assert.Equal(ZoneWorld.SysMsgPetCannotUseItem, LastSysMsgId(bench));
        Assert.False(hatch.Summon.Pet.Inventory.Items.Single(i => i.ItemId == StriderChest).IsEquipped);
    }

    [Fact]
    public async Task Evolved_strider_keeps_saved_hatchling_gear_unequipped_in_bag()
    {
        const int oid = 880_121;
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Evo", new StoredItem(StriderBugle, 1, -1, 56, oid));
        bench.Store.SavePet(new StoredPet(oid, owner.ObjectId, WindHatchling, "", 56, 500_000, 400, 200, 800, []));
        bench.Store.CommitEconomy([], [], null,
            [new EconomyPetBagWrite(owner.Session.Account, owner.ObjectId, oid)
            {
                Items = [new StoredItem(HatchlingChest, 1, (int)PaperdollSlot.Chest, 0, 880_122)],
            }]);
        var strider = await SummonWithCollarAsync(bench, owner, StriderBugle);
        Assert.Equal(WindStrider, strider.NpcId);
        var item = strider.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == HatchlingChest);
        Assert.False(item.IsEquipped);
        Assert.Equal(1, strider.Summon.Pet.Inventory.CountOf(HatchlingChest));
        strider.Summon.Pet.Fed = strider.Summon.Pet.Template.At(strider.Level).MaxMeal;
        owner.Player.CombatUntilUnixMs = 0;
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.Unsummon }, Ct));
        var saved = bench.Store.FindPet(oid)!.Items.Single(i => i.ItemId == HatchlingChest);
        Assert.Equal(-1, saved.EquippedSlot);
        Assert.Equal(1, saved.Count);
    }

    [Fact]
    public async Task Equipping_second_weapon_replaces_first_weapon_stats()
    {
        var (bench, _) = Open();
        var owner = await OwnerAsync(bench, "Swap",
            new StoredItem(IronCanine, 1, -1, 0, 880_131), new StoredItem(ShiningCanine, 1, -1, 0, 880_132));
        var wolf = await SummonWolfWithBagAsync(bench, owner, IronCanine, ShiningCanine);
        var oracle = Wolf15BaseOracle();
        int first = wolf.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine).ObjectId;
        int second = wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == ShiningCanine).ObjectId;
        Assert.Null(await UsePetItem(bench, owner, first));
        Assert.Equal(277, LastSummonInfo(bench).PAtkSpd);
        Assert.Null(await UsePetItem(bench, owner, second));
        var info = LastSummonInfo(bench);
        Assert.Equal((int)Math.Round(oracle.PAtk + 7), info.PAtk);
        Assert.Equal(277, info.PAtkSpd);
        Assert.False(wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == IronCanine).IsEquipped);
        Assert.True(wolf.Summon.Pet.Inventory.Items.Single(i => i.ItemId == ShiningCanine).IsEquipped);
    }

    [Fact]
    public async Task Two_wolves_equip_weapons_independently()
    {
        var (bench, _) = Open();
        var ownerA = await OwnerAsync(bench, "WolfA", new StoredItem(IronCanine, 1, -1, 0, 880_141));
        var ownerB = await OwnerAsync(bench, "WolfB", new StoredItem(IronCanine, 1, -1, 0, 880_142));
        var wolfA = await SummonWolfWithBagAsync(bench, ownerA, IronCanine);
        var wolfB = await SummonWolfWithBagAsync(bench, ownerB, IronCanine);
        var oracle = Wolf15BaseOracle();
        int oidA = wolfA.Summon!.Pet!.Inventory.Items.Single(i => i.ItemId == IronCanine).ObjectId;
        Assert.Null(await UsePetItem(bench, ownerA, oidA));
        Assert.Equal((int)Math.Round(oracle.PAtk + 4), LastSummonInfo(bench).PAtk);
        Assert.Equal(277, wolfA.PAtkSpd);
        Assert.Equal((int)Math.Round(oracle.PAtk), (int)Math.Round(wolfB.PAtk));
        Assert.Equal(oracle.PAtkSpd, wolfB.PAtkSpd);
    }
}