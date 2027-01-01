using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class CrystallizeRulesUnitTests
{
    [Fact]
    public void Request_round_trips_object_id_and_count()
    {
        var back = NetCodec.DecodeCrystallizeItemRequest(NetCodec.EncodeCrystallizeItemRequest(
            new CrystallizeItemRequestMsg { ObjectId = 42, Count = 3 }));
        Assert.Equal(42, back.ObjectId);
        Assert.Equal(3, back.Count);
        Assert.Equal(0x03E5, NetOpcode.RequestCrystallizeItem);
    }

    [Theory]
    [InlineData(CrystalGrade.None, 5, false)]
    [InlineData(CrystalGrade.D, 1, true)]
    [InlineData(CrystalGrade.D, 0, false)]
    [InlineData(CrystalGrade.C, 1, false)]
    [InlineData(CrystalGrade.C, 2, true)]
    [InlineData(CrystalGrade.B, 2, false)]
    [InlineData(CrystalGrade.B, 3, true)]
    [InlineData(CrystalGrade.A, 4, true)]
    [InlineData(CrystalGrade.S, 4, false)]
    [InlineData(CrystalGrade.S, 5, true)]
    public void Skill_gate_matches_grade_level(CrystalGrade grade, int skillLevel, bool allowed)
    {
        Assert.Equal(allowed, CrystallizeRules.SkillAllows(grade, skillLevel));
        if (grade != CrystalGrade.None)
            Assert.Equal((int)grade, CrystallizeRules.RequiredSkillLevel(grade));
    }

    [Fact]
    public void Yield_uses_enchant_crystal_count_times_stack_amount()
    {
        var saber = TestCatalogs.Game.Items.Require(123);
        int enchant = 3;
        int pieces = 2;
        Assert.Equal(EnchantRules.CrystalCountAt(saber, enchant) * pieces,
            CrystallizeRules.Yield(saber, enchant, pieces));
    }
}

/// <summary>Mobius <c>RequestCrystallizeItem</c> on <see cref="ZoneWorld"/> — skill gate, ledger, equip, and economy guards.</summary>
[Trait("Category", "Integration")]
public sealed class CrystallizeIntegrationTests
{
    const int Saber = 123;
    const int BoneHelmet = 45;
    const int CompositeArmor = 60;
    const int StackableScrap = 99_001;
    const int RHand = (int)PaperdollSlot.RHand;
    const int CrystalD = 1458;

    static List<SystemMessageMsg> Lines(WorldBench bench) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Select(call => (SystemMessageMsg)call[1]!).ToList();

    static GameData StackableCrystallizeGame()
    {
        var data = GameData.LoadDefault();
        var templates = data.Items.Templates.ToList();
        templates.Add(new ItemTemplate(
            StackableScrap,
            "Stack Scrap",
            ItemKind.Weapon,
            BodySlot.RightHand,
            "icon.test",
            WeaponType.Sword,
            Stackable: true,
            Crystal: CrystalGrade.D,
            CrystalCount: 10,
            Enchantable: true));
        return GameData.From(new ItemCatalog(templates), data.StarterKits);
    }

    static ItemTemplate FirstCrystallizable(WorldBench kit, CrystalGrade grade) =>
        kit.Game.Items.Templates.First(t =>
            t.Crystal == grade && t.CrystalCount > 0 && !t.Stackable && EnchantRules.IsCrystallizable(t));

    [Fact]
    public async Task Crystallize_destroys_the_item_and_grants_crystals_on_the_ledger()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        var template = FirstCrystallizable(kit, CrystalGrade.D);
        var piece = me.Inventory.Add(template.Id, 1);
        me.Player.LearnedSkills[CrystallizeRules.SkillId] = 1;
        int before = kit.Ledger.Entries.Count;

        Assert.Null(await kit.World.TryCrystallizeItemAsync(me.Session, piece.ObjectId, 1, CancellationToken.None));
        Assert.Null(me.Inventory.Find(piece.ObjectId));
        int crystalId = EnchantRules.CrystalItemId(CrystalGrade.D);
        int yield = CrystallizeRules.Yield(template, 0, 1);
        Assert.Equal(yield, me.Inventory.FindByItemId(crystalId)!.Count);
        Assert.Contains(kit.Ledger.Entries.Skip(before),
            e => e.Transaction.Kind == LedgerTxKind.Crystallize && e.Transaction.Reference == template.Id);
        Assert.Contains(Lines(kit), line => line.Id == CrystallizeProtocol.Crystallized);
    }

    [Fact]
    public async Task Missing_skill_does_not_destroy_the_item()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        var template = FirstCrystallizable(kit, CrystalGrade.D);
        var piece = me.Inventory.Add(template.Id, 1);

        Assert.Equal(CrystallizeProtocol.SkillTooLow, await kit.World.TryCrystallizeItemAsync(me.Session, piece.ObjectId, 1, CancellationToken.None));
        Assert.NotNull(me.Inventory.Find(piece.ObjectId));
        Assert.DoesNotContain(kit.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.Crystallize);
    }

    [Fact]
    public async Task Non_crystallizable_item_is_logged_and_kept()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        var template = kit.Game.Items.Templates.First(t => t.Crystal == CrystalGrade.None && !EnchantRules.IsCrystallizable(t));
        var piece = me.Inventory.Add(template.Id, 1);
        int count = piece.Count;

        Assert.Equal(CrystallizeProtocol.NotCrystallizable, await kit.World.TryCrystallizeItemAsync(me.Session, piece.ObjectId, 1, CancellationToken.None));
        Assert.Equal(count, me.Inventory.Find(piece.ObjectId)!.Count);
        Assert.DoesNotContain(kit.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.Crystallize);
    }

    [Fact]
    public async Task Grade_above_the_skill_sends_sysmsg_562_and_refusal()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        var piece = me.Inventory.Add(CompositeArmor, 1);
        me.Player.LearnedSkills[CrystallizeRules.SkillId] = 1;

        Assert.Equal(CrystallizeProtocol.SkillTooLow, await kit.World.TryCrystallizeItemAsync(me.Session, piece.ObjectId, 1, CancellationToken.None));
        Assert.NotNull(me.Inventory.Find(piece.ObjectId));
        Assert.Contains(Lines(kit), line => line.Id == CrystallizeProtocol.SkillLow);
        var refusal = Assert.Single(kit.World.Refusals, r => r.Code == CrystallizeProtocol.SkillTooLow);
        Assert.Equal(CrystallizeProtocol.SkillLow, refusal.LineId);
    }

    [Fact]
    public async Task Crystallize_skill_from_known_skills_gates_the_grade()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        var piece = me.Inventory.Add(BoneHelmet, 1);
        me.Player.KnownSkills[CrystallizeRules.SkillId] = 1;

        Assert.Null(await kit.World.TryCrystallizeItemAsync(me.Session, piece.ObjectId, 1, CancellationToken.None));
        Assert.Null(me.Inventory.Find(piece.ObjectId));
        Assert.True(me.Inventory.CountOf(CrystalD) > 0);
    }

    [Fact]
    public async Task A_foreign_object_id_is_not_owned()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        me.Player.LearnedSkills[CrystallizeRules.SkillId] = 5;
        int ledgerBefore = kit.Ledger.Entries.Count;

        Assert.Equal(InventoryProtocol.NotOwned, await kit.World.TryCrystallizeItemAsync(me.Session, 9_999, 1, CancellationToken.None));
        Assert.Equal(ledgerBefore, kit.Ledger.Entries.Count);
        Assert.Contains(kit.World.Refusals, r => r.Code == InventoryProtocol.NotOwned);
    }

    [Fact]
    public async Task Invalid_count_is_refused_without_touching_the_stack()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, game: StackableCrystallizeGame());
        var me = await kit.EnterAsync();
        var row = me.Inventory.Add(StackableScrap, 5);
        me.Player.LearnedSkills[CrystallizeRules.SkillId] = 1;

        Assert.Equal("bad_request", await kit.World.TryCrystallizeItemAsync(me.Session, row.ObjectId, 0, CancellationToken.None));
        Assert.Equal("bad_request", await kit.World.TryCrystallizeItemAsync(me.Session, row.ObjectId, 99, CancellationToken.None));
        Assert.Equal(5, me.Inventory.Find(row.ObjectId)!.Count);
        Assert.DoesNotContain(kit.Ledger.Entries, e => e.Transaction.Kind == LedgerTxKind.Crystallize);
    }

    [Fact]
    public async Task Partial_stack_crystallize_leaves_the_remainder()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, game: StackableCrystallizeGame());
        var me = await kit.EnterAsync();
        var template = kit.Game.Items.Require(StackableScrap);
        var row = me.Inventory.Add(StackableScrap, 5);
        me.Player.LearnedSkills[CrystallizeRules.SkillId] = 1;
        int yieldEach = CrystallizeRules.Yield(template, 0, 1);

        Assert.Null(await kit.World.TryCrystallizeItemAsync(me.Session, row.ObjectId, 2, CancellationToken.None));
        Assert.Equal(3, me.Inventory.Find(row.ObjectId)!.Count);
        Assert.Equal(yieldEach * 2, me.Inventory.CountOf(CrystalD));
    }

    [Fact]
    public async Task Enchanted_item_yields_crystal_count_at_enchant()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync("ench", items: [new StoredItem(Saber, 1, -1, 3)]);
        me.Player.LearnedSkills[CrystallizeRules.SkillId] = 1;
        var template = kit.Game.Items.Require(Saber);
        var piece = me.Inventory.FindByItemId(Saber)!;
        int expected = EnchantRules.CrystalCountAt(template, 3);

        Assert.Null(await kit.World.TryCrystallizeItemAsync(me.Session, piece.ObjectId, 1, CancellationToken.None));
        Assert.Equal(expected, me.Inventory.CountOf(CrystalD));
        Assert.Null(me.Inventory.FindByItemId(Saber));
    }

    [Fact]
    public async Task Equipped_enchanted_piece_is_unequipped_and_maxima_refresh()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync("equip", items: [new StoredItem(Saber, 1, RHand, 3)]);
        me.Player.LearnedSkills[CrystallizeRules.SkillId] = 1;
        var template = kit.Game.Items.Require(Saber);
        var piece = me.Inventory.FindByItemId(Saber)!;
        int baselinePatk = kit.World.BuildUserInfo(me.Player).PAtk;
        Assert.True(piece.IsEquipped);
        Assert.True(baselinePatk > 0);

        Assert.Null(await kit.World.TryCrystallizeItemAsync(me.Session, piece.ObjectId, 1, CancellationToken.None));

        Assert.Contains(Lines(kit), line => line.Id == EnchantProtocol.EquipmentRemoved);
        var info = kit.World.BuildUserInfo(me.Player);
        Assert.Equal(0, info.Paperdoll[RHand].ItemId);
        Assert.True(info.PAtk < baselinePatk);
        Assert.Equal(EnchantRules.CrystalCountAt(template, 3), me.Inventory.CountOf(CrystalD));
        Assert.Contains(Lines(kit), line => line.Id == CrystallizeProtocol.Earned);
    }

    [Fact]
    public async Task Private_store_open_blocks_crystallize_with_sysmsg_1065()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var me = await kit.EnterAsync();
        var piece = me.Inventory.Add(BoneHelmet, 1);
        me.Player.LearnedSkills[CrystallizeRules.SkillId] = 1;
        me.Player.PrivateStoreType = PrivateStoreProtocol.TypeSell;
        int ledgerBefore = kit.Ledger.Entries.Count;

        Assert.Equal(CrystallizeProtocol.StoreOpen, await kit.World.TryCrystallizeItemAsync(me.Session, piece.ObjectId, 1, CancellationToken.None));
        Assert.NotNull(me.Inventory.Find(piece.ObjectId));
        Assert.Equal(ledgerBefore, kit.Ledger.Entries.Count);
        Assert.Contains(Lines(kit), line => line.Id == CrystallizeProtocol.StoreBlocked);
        Assert.Contains(kit.World.Refusals, r => r.Code == CrystallizeProtocol.StoreOpen && r.LineId == CrystallizeProtocol.StoreBlocked);
    }

    [Fact]
    public async Task Active_trade_blocks_crystallize_with_sysmsg_1065()
    {
        var kit = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
        var seller = await kit.EnterAsync("tradea");
        var buyer = await kit.EnterAsync("tradeb");
        var piece = seller.Inventory.Add(BoneHelmet, 1);
        seller.Player.LearnedSkills[CrystallizeRules.SkillId] = 1;

        Assert.Null(await kit.World.TryTradeRequestAsync(
            seller.Session, new TradeRequestMsg { TargetObjectId = buyer.ObjectId }, CancellationToken.None));
        Assert.Null(await kit.World.TryTradeAnswerAsync(
            buyer.Session,
            new TradeAnswerRequestMsg { RequestorObjectId = seller.ObjectId, Response = 1 },
            CancellationToken.None));

        int ledgerBefore = kit.Ledger.Entries.Count;
        Assert.Equal(CrystallizeProtocol.StoreOpen,
            await kit.World.TryCrystallizeItemAsync(seller.Session, piece.ObjectId, 1, CancellationToken.None));
        Assert.NotNull(seller.Inventory.Find(piece.ObjectId));
        Assert.Equal(ledgerBefore, kit.Ledger.Entries.Count);
        Assert.Contains(Lines(kit), line => line.Id == CrystallizeProtocol.StoreBlocked);
    }
}