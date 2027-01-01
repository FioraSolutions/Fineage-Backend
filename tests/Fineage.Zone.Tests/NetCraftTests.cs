using Fineage.Game.Economy;
using Fineage.Game.Recipes;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Self-craft (#281): learn recipe scroll → book → make wooden arrows.</summary>
[Trait("Category", "Integration")]
public sealed class NetCraftTests
{
    const int RecipeListId = 1;
    const int RecipeItemId = 1666;
    const int Stem = 1864;
    const int IronOre = 1869;
    const int WoodenArrow = 17;

    static (NetTestKit Kit, NetBridgeRecorder Rec) World()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return (kit, rec);
    }

    static object? Last(NetBridgeRecorder rec, string method) =>
        rec.Of(method).Count == 0 ? null : rec.Of(method).Last()[1];

    [Fact]
    public async Task Learn_recipe_and_craft_wooden_arrows()
    {
        var (kit, rec) = World();
        var (session, player) = await kit.EnterAsync(classId: 0);
        // Dwarven Create Item is not auto for fighters — grant level 1 for the test.
        player.LearnedSkills[RecipeCatalog.CreateDwarvenSkillId] = 1;
        kit.World.RefreshKnownSkills(player);
        Assert.True(player.KnownSkills.ContainsKey(RecipeCatalog.CreateDwarvenSkillId));

        player.Inventory!.Add(RecipeItemId, 1);
        player.Inventory.Add(Stem, 4);
        player.Inventory.Add(IronOre, 2);
        player.CurMp = Math.Max(player.CurMp, 50);
        int mpBefore = player.CurMp;

        var scroll = player.Inventory.FindByItemId(RecipeItemId)!;
        Assert.Null(await kit.World.TryUseItemAsync(session, scroll.ObjectId, default));
        Assert.Contains(RecipeListId, player.KnownRecipes);
        Assert.Equal(0, player.Inventory.CountOf(RecipeItemId));

        Assert.Null(await kit.World.TryRecipeBookOpenAsync(session, new RecipeBookOpenMsg { Dwarven = true }, default));
        var book = Assert.IsType<Fineage.Protocol.RecipeBookListMsg>(
            Last(rec, nameof(IWorldEventPublisher.FanoutRecipeBookList)));
        Assert.Equal(1, book.Dwarven);
        Assert.Contains(RecipeListId, book.RecipeIds);

        Assert.Null(await kit.World.TryRecipeMakeSelfAsync(session, new RecipeMakeSelfMsg { RecipeId = RecipeListId }, default));
        var info = Assert.IsType<Fineage.Protocol.RecipeItemMakeInfoMsg>(
            Last(rec, nameof(IWorldEventPublisher.FanoutRecipeItemMakeInfo)));
        Assert.Equal(RecipeListId, info.RecipeId);
        Assert.Equal(0, info.Result);
        Assert.Equal(0, player.Inventory.CountOf(Stem));
        Assert.Equal(0, player.Inventory.CountOf(IronOre));
        Assert.Equal(500, player.Inventory.CountOf(WoodenArrow));
        Assert.Equal(mpBefore - 30, player.CurMp);

        var bag = LedgerAccount.Inventory(player.ObjectId);
        var crafting = LedgerAccount.Of(SystemAccount.Crafting);
        var craft = Assert.Single(kit.Ledger.Entries, entry => entry.Transaction.Kind == LedgerTxKind.Craft).Transaction;
        Assert.Equal((player.ObjectId, RecipeListId), (craft.CausedBy, craft.Reference));
        Assert.Equal(
            [(bag, WoodenArrow, 500L), (crafting, WoodenArrow, -500L), (bag, Stem, -4L), (crafting, Stem, 4L),
                (bag, IronOre, -2L), (crafting, IronOre, 2L)],
            craft.Postings.Select(posting => (posting.Account, posting.ItemId, posting.Amount)));
    }

    [Fact]
    public async Task Make_without_materials_is_refused()
    {
        var (kit, _) = World();
        var (session, player) = await kit.EnterAsync(classId: 0);
        player.LearnedSkills[RecipeCatalog.CreateDwarvenSkillId] = 1;
        kit.World.RefreshKnownSkills(player);
        player.KnownRecipes.Add(RecipeListId);
        player.CurMp = 100;

        Assert.Equal(CraftProtocol.Materials,
            await kit.World.TryRecipeMakeSelfAsync(session, new RecipeMakeSelfMsg { RecipeId = RecipeListId }, default));
        Assert.DoesNotContain(kit.Ledger.Entries, e => e.Transaction.Kind != LedgerTxKind.StarterKit);
    }

    [Fact]
    public async Task Make_self_refuses_when_mp_below_recipe_catalog_consume()
    {
        var (kit, _) = World();
        var (session, player) = await kit.EnterAsync(classId: 0);
        player.LearnedSkills[RecipeCatalog.CreateDwarvenSkillId] = 1;
        kit.World.RefreshKnownSkills(player);
        player.KnownRecipes.Add(RecipeListId);
        player.Inventory!.Add(Stem, 4);
        player.Inventory.Add(IronOre, 2);
        player.CurMp = 29;

        Assert.Equal(CraftProtocol.Mp,
            await kit.World.TryRecipeMakeSelfAsync(session, new RecipeMakeSelfMsg { RecipeId = RecipeListId }, default));
        Assert.Equal(29, player.CurMp);
        Assert.Equal(4, player.Inventory.CountOf(Stem));
    }

    [Fact]
    public void Wooden_arrow_recipe_rates_and_costs_come_from_recipes_json()
    {
        Assert.True(TestCatalogs.Game.Recipes.TryGet(RecipeListId, out var recipe));
        Assert.Equal(30, recipe.MpConsume);
        Assert.Equal(100, recipe.SuccessRate);
        Assert.Equal(Stem, recipe.Ingredients[0].ItemId);
        Assert.Equal(4, recipe.Ingredients[0].Count);
    }

    [Fact]
    public async Task Make_self_failed_roll_still_consumes_mp_and_materials()
    {
        const int QuestRecipeId = 322;
        const int Ingredient = 3845;
        const int MpConsume = 100;
        Assert.True(TestCatalogs.Game.Recipes.TryGet(QuestRecipeId, out var recipe));
        Assert.Equal(25, recipe.SuccessRate);

        for (ulong seed = 0; seed < 20_000; seed++)
        {
            using var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, simulationSeed: seed);
            var (session, player) = await kit.EnterAsync(classId: 0);
            player.LearnedSkills[RecipeCatalog.CreateDwarvenSkillId] = recipe.Level;
            kit.World.RefreshKnownSkills(player);
            player.KnownRecipes.Add(QuestRecipeId);
            player.Inventory!.Add(Ingredient, 1);
            player.CurMp = MpConsume + 5;

            string? error = await kit.World.TryRecipeMakeSelfAsync(session, new RecipeMakeSelfMsg { RecipeId = QuestRecipeId }, default);
            if (error != null)
                continue;
            if (player.Inventory.CountOf(Ingredient) == 0 && player.CurMp == 5)
                return;
        }

        throw new Xunit.Sdk.XunitException("no failing craft roll found in seed scan — success-rate consume path not exercised");
    }
}
