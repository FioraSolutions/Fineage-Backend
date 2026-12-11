using Fineage.Accounts;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// Phase 2 characterisation of a live data-loss bug (#1181), found while fixing the deleted-character path.
/// <para>
/// Recipes and the friend / block lists have no normalized table: <c>007_character_recipes.sql</c> is a
/// <c>SELECT 1</c> placeholder, and <c>NormalizedStoreReader</c> never reads them. Their only home is the
/// <c>store_snapshot</c> JSON, which the store loads into memory at boot. The first read that hydrates a character
/// from SQL (<see cref="PostgresAccountStore.List"/>, <c>FindById</c>, <c>ListAllCharacters</c>) replaces the in-memory
/// row with the SQL projection, whose recipe / friend / block fields are null, so the saved data is gone from memory
/// and the next snapshot write drops it from the backup too.
/// </para>
/// <para>
/// This test pins the mechanism, not the plumbing: it hydrates exactly what the SQL reader produces. It must be
/// inverted (recipes and friends survive) when #1181 lands the normalized tables.
/// </para>
/// </summary>
public sealed class RecipesAndSocialHydrationLossTests
{
    [Fact]
    public void Hydrating_from_sql_wipes_recipes_and_social_lists_held_only_in_the_snapshot()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("phase2", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            "phase2", "Cook", 0, 0, 0, out var created, items: [new StoredItem(57, 1, -1, 0, 100_001)]));
        Assert.NotNull(created);

        int id = created.Id;
        Assert.True(store.TryReplaceKnownRecipes("phase2", id, [23, 42]));
        Assert.True(store.TryReplaceFriends("phase2", id, [new StoredSocial(7, "Friend")]));
        Assert.True(store.TryReplaceBlocked("phase2", id, [new StoredSocial(8, "Blocked")], blockAll: true));

        var before = store.FindById("phase2", id)!;
        Assert.Equal(2, before.KnownRecipes!.Count);
        Assert.Single(before.Friends!);
        Assert.Single(before.Blocked!);
        Assert.True(before.BlockAll);

        // Exactly what NormalizedStoreReader.Materialize returns today: no recipe / friend / block columns exist.
        var fromSql = before with
        {
            KnownRecipes = null,
            Friends = null,
            Blocked = null,
            BlockAll = false,
        };
        store.HydrateCharacter(fromSql);

        var after = store.FindById("phase2", id)!;
        Assert.Null(after.KnownRecipes);
        Assert.Null(after.Friends);
        Assert.Null(after.Blocked);
        Assert.False(after.BlockAll);
    }
}
