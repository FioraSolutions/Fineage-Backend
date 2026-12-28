using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Recipes;
using Fineage.Game.Shops;
using Fineage.Protocol;
using Fineage.Zone.Craft;
using Fineage.Zone.Trade;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius self-craft (#281): learn recipe scrolls into the book, open book, make-self
/// (materials + MP + create-skill level + success rate). Manufacture → <c>ZoneWorldManufacture</c>.
/// </summary>
public sealed partial class ZoneWorld
{
    public Task<string?> TryRecipeBookOpenAsync(ZoneSession session, RecipeBookOpenMsg request, CancellationToken ct)
    {
        if (request == null)
            return Task.FromResult<string?>("bad_request");
        if (!session.InWorld)
            return Task.FromResult<string?>("world");
        return Task.FromResult(WithDeferredInventoryPersist(() => TryRecipeBookOpen(session, request)));
    }

    public Task<string?> TryRecipeMakeSelfAsync(ZoneSession session, RecipeMakeSelfMsg request, CancellationToken ct)
    {
        if (request == null)
            return Task.FromResult<string?>("bad_request");
        if (!session.InWorld)
            return Task.FromResult<string?>("world");
        // The Postgres inventory write runs after the change, once per step (B8).
        return Task.FromResult(WithDeferredInventoryPersist(() => TryRecipeMakeSelf(session, request)));
    }

    public Task<string?> TryRecipeBookDestroyAsync(ZoneSession session, RecipeBookDestroyMsg request, CancellationToken ct)
    {
        if (request == null)
            return Task.FromResult<string?>("bad_request");
        if (!session.InWorld)
            return Task.FromResult<string?>("world");
        return Task.FromResult(TryRecipeBookDestroy(session, request));
    }

    /// <summary>Mobius recipe-scroll use: register the recipe list id and consume one scroll.</summary>
    string? TryLearnRecipeFromItem(ZoneSession session, ZoneEntity player, ItemInstance item)
    {
        bool resolved = _game.Recipes.TryGetByRecipeItem(item.ItemId, out var recipe);
        if (CraftRules.LearnScrollError(resolved, resolved && player.KnownRecipes.Contains(recipe!.Id)) is { } learnError)
            return Refuse(session, "craft", "learn-scroll", learnError, 0,
                $"recipe scroll item {item.ItemId}: {learnError}");
        if (player.Inventory == null)
            return Refuse(session, "craft", "learn-scroll", InventoryProtocol.Blocked, 0, "no inventory");
        if (!RecordConsumeOne(player, item, recipe.Id, out bool removedEntirely))
            return Refuse(session, "craft", "learn-scroll", InventoryProtocol.Blocked, 0,
                $"recipe scroll item {item.ItemId} could not be consumed");

        player.KnownRecipes.Add(recipe.Id);
        PersistKnownRecipes(session, player);

        var changes = new List<InventoryUpdateEntryMsg>();
        if (removedEntirely)
            changes.Add(InventoryMessages.RemoveRow(item, -1));
        else
            changes.Add(InventoryMessages.ChangeRow(InventoryChange.Modify, item));
        SaveInventory(session, player.Inventory);
        NotifyLine(player.ObjectId, 0, $"You learned {recipe.Name}.");
        return null;
    }

    string? TryRecipeBookOpen(ZoneSession session, RecipeBookOpenMsg request)
    {
        if (!IsLive(session) || !_byId.TryGetValue(session.ObjectId, out var player))
            return "world";
        SendRecipeBookList(player, request.Dwarven);
        return null;
    }

    /// <summary>
    /// Mobius <c>RequestRecipeBookDestroy</c>: drop one list id from the book, persist, refresh that tab.
    /// Unknown / unlearned ids log and leave the book unchanged (#935).
    /// </summary>
    string? TryRecipeBookDestroy(ZoneSession session, RecipeBookDestroyMsg request)
    {
        if (!IsLive(session) || !_byId.TryGetValue(session.ObjectId, out var player))
            return "world";

        if (!_game.Recipes.TryGet(request.RecipeId, out var recipe))
        {
            ZoneLog.Error(
                $"[craft] recipe-book destroy: recipe {request.RecipeId} missing from recipes.json — book unchanged");
            return null;
        }

        if (!player.KnownRecipes.Remove(request.RecipeId))
        {
            ZoneLog.Error(
                $"[craft] recipe-book destroy: recipe {request.RecipeId} not in KnownRecipes for object={player.ObjectId} — book unchanged");
            return null;
        }

        PersistKnownRecipes(session, player);
        SendRecipeBookList(player, recipe.Dwarven);
        return null;
    }

    void SendRecipeBookList(ZoneEntity player, bool dwarven)
    {
        var ids = player.KnownRecipes
            .Where(id => _game.Recipes.TryGet(id, out var r) && r.Dwarven == dwarven)
            .OrderBy(id => id)
            .ToArray();
        NetBridge?.FanoutRecipeBookList([player.ObjectId], new RecipeBookListMsg
        {
            Dwarven = dwarven ? 1 : 0,
            RecipeIds = ids
        });
    }

    string? TryRecipeMakeSelf(ZoneSession session, RecipeMakeSelfMsg request)
    {
        if (!IsLive(session) || !_byId.TryGetValue(session.ObjectId, out var player) || player.Inventory == null)
            return "world";
        bool recipeKnown = _game.Recipes.TryGet(request.RecipeId, out var recipe);
        int skillId = recipeKnown
            ? (recipe!.Dwarven ? RecipeCatalog.CreateDwarvenSkillId : RecipeCatalog.CreateCommonSkillId)
            : 0;
        bool skillOk = recipeKnown
            && player.KnownSkills.TryGetValue(skillId, out int skillLevel)
            && skillLevel >= recipe!.Level;
        if (CraftRules.MakeSelfError(
                dead: player.Dead,
                privateStoreOpen: player.PrivateStoreType != PrivateStoreProtocol.TypeNone,
                inTrade: _tradeByPlayer.ContainsKey(player.ObjectId),
                recipeKnown: recipeKnown,
                recipeLearned: recipeKnown && player.KnownRecipes.Contains(recipe!.Id),
                skillLevelOk: skillOk,
                curMp: player.CurMp,
                mpConsume: recipeKnown ? recipe!.MpConsume : 0) is { } makeError)
            return Refuse(session, "craft", "make-self", makeError, 0, $"recipe {request.RecipeId}: {makeError}");

        foreach (var ing in recipe!.Ingredients)
        {
            if (player.Inventory.CountOf(ing.ItemId) < ing.Count)
                return Refuse(session, "craft", "make-self", CraftProtocol.Materials, 0,
                    $"recipe {recipe.Id} wants {ing.Count} of item {ing.ItemId}");
        }

        // Weight/slots for the product (Mobius validates capacity before consume).
        var productOffers = new List<TradeOfferRow>
        {
            new()
            {
                InventoryObjectId = 0,
                ItemId = recipe.Production.ItemId,
                Count = recipe.Production.Count,
                EnchantLevel = 0
            }
        };
        // IncomingDenyOf uses FindByItemId for stackables — product object id unused.
        var deny = IncomingDenyOf(player, productOffers);
        if (deny == TradeRules.IncomingDeny.Weight)
            return Refuse(session, "craft", "make-self", PrivateStoreProtocol.Weight, 0, "bag weight limit");
        if (deny == TradeRules.IncomingDeny.Slots)
            return Refuse(session, "craft", "make-self", PrivateStoreProtocol.Slots, 0, "bag slot limit");

        var move = BeginCraft(player, null, recipe.Id, out var bagBefore);
        var changes = new List<InventoryUpdateEntryMsg>();
        foreach (var ing in recipe.Ingredients)
        {
            int left = ing.Count;
            while (left > 0)
            {
                var stack = player.Inventory.FindByItemId(ing.ItemId);
                if (stack == null)
                    return Refuse(session, "craft", "make-self", CraftProtocol.Materials, 0,
                        $"recipe {recipe.Id} lost stack of item {ing.ItemId} during consume");
                int take = Math.Min(left, stack.Count);
                if (!player.Inventory.TryRemoveFromStack(stack, take, out bool gone))
                    return Refuse(session, "craft", "make-self", CraftProtocol.Materials, 0,
                        $"recipe {recipe.Id} could not take {take} of item {ing.ItemId}");
                if (gone)
                    changes.Add(InventoryMessages.RemoveRow(stack, -1));
                else
                    changes.Add(InventoryMessages.ChangeRow(InventoryChange.Modify, stack));
                left -= take;
            }
        }

        player.CurMp -= recipe.MpConsume;
        if (NetBridge != null)
        {
            NetBridge.FanoutStatusUpdate([player.ObjectId], new StatusUpdateMsg
            {
                ObjectId = player.ObjectId,
                WireGeneration = RequireWireGeneration(player),
                AttributeIds = [InterludeStatus.CurMp, InterludeStatus.MaxMp],
                Values = [player.CurMp, player.MaxMp]
            });
        }

        bool success = CraftRules.Succeeds(recipe.SuccessRate, Rng(_spawnRandom, player).Next(100));
        int result = success ? 0 : 1;
        if (success)
        {
            int before = player.Inventory.CountOf(recipe.Production.ItemId);
            var made = player.Inventory.Add(recipe.Production.ItemId, recipe.Production.Count);
            bool stackable = made.Template.Stackable;
            int change = !stackable || before == 0 ? InventoryChange.Add : InventoryChange.Modify;
            changes.Add(InventoryMessages.ChangeRow(change, made));
        }

        FinishCraft(move, player, bagBefore, null, 0);
        SaveInventory(session, player.Inventory);
        if (changes.Count > 0)
        {
            SelfUserInfo(player);
        }

        NetBridge?.FanoutRecipeItemMakeInfo([player.ObjectId], new RecipeItemMakeInfoMsg
        {
            RecipeId = recipe.Id,
            Result = result,
            CurrentMp = player.CurMp,
            MaxMp = player.MaxMp
        });
        // Fail still consumed materials/MP (Mobius); tell the client via RecipeItemMakeInfo, not Reject.
        return null;
    }

    /// <summary>
    /// Opens the ledger move of a craft before anything is consumed, observing the customer's bag and the maker's
    /// when someone else makes it.
    /// </summary>
    LedgerMove BeginCraft(ZoneEntity customer, ZoneEntity? maker, int recipeId, out LedgerHoldings bagBefore)
    {
        var move = BeginLedgerMove(LedgerTxKind.Craft, customer.ObjectId, recipeId);
        bagBefore = HoldingsOf(customer.Inventory!);
        move.Observe(LedgerAccount.Inventory(customer.ObjectId), bagBefore);
        if (maker != null)
            ObserveLedger(move, LedgerAccount.Inventory(maker.ObjectId));
        return move;
    }

    /// <summary>
    /// Records the craft: the customer's bag change goes against <see cref="SystemAccount.Crafting"/>, which passes
    /// the fee on to the maker.
    /// </summary>
    void FinishCraft(LedgerMove move, ZoneEntity customer, LedgerHoldings bagBefore, ZoneEntity? maker, long fee)
    {
        var crafting = LedgerAccount.Of(SystemAccount.Crafting);
        var bag = LedgerAccount.Inventory(customer.ObjectId);
        PostChange(move, bag, bagBefore, HoldingsOf(customer.Inventory!), crafting);
        if (maker != null && fee > 0)
        {
            move.Post(crafting, ShopTrade.AdenaItemId, -fee);
            move.Post(LedgerAccount.Inventory(maker.ObjectId), ShopTrade.AdenaItemId, fee);
        }

        if (move.HasPostings)
            move.Commit(LedgerHoldingsOf);
    }

    void LoadKnownRecipes(ZoneEntity entity, Fineage.Accounts.CharacterRecord? stored)
    {
        entity.KnownRecipes.Clear();
        if (stored?.KnownRecipes == null)
            return;
        foreach (int id in stored.KnownRecipes)
        {
            if (id <= 0)
                continue;
            // Saved rows were checked at enter (StoredStateAudit), so a missing recipe here is a bug, not data.
            if (!_game.Recipes.TryGet(id, out _))
                throw new Fineage.Zone.Persistence.StoredStateException(
                    $"character {entity.ObjectId} '{entity.Name}' cannot load its recipe book",
                    [new Fineage.Zone.Persistence.StoredStateIssue(Fineage.Zone.Persistence.StoredStateSeverity.Error,
                        Fineage.Zone.Persistence.StoredStateIssue.MissingReference, $"character {entity.ObjectId}", "recipe", id,
                        "no recipe in data/recipes.json")]);
            entity.KnownRecipes.Add(id);
        }
    }

    void PersistKnownRecipes(ZoneSession session, ZoneEntity player) =>
        _persist.ReplaceKnownRecipes(session,
            player.KnownRecipes.OrderBy(id => id).ToArray());
}
