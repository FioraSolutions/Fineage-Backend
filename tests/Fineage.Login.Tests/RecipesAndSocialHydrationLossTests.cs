using Fineage.Accounts;
using Fineage.Testing.Postgres;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Login.Tests;

/// <summary>
/// Recipes and the friend / block lists used to live only in <c>store_snapshot</c> (#1224). A character read from SQL
/// carried none of them, hydration replaced the in-memory row with that partial projection, and the next snapshot write
/// dropped them from the backup too — so an ordinary restart silently wiped the recipe book, the friend list, the block
/// list and <c>blockAll</c>.
/// <para>
/// The invariant these tests hold: an empty list is a valid state and <b>no row</b> is not the same thing. SQL now has
/// the columns, so a restart reads back exactly what was saved; and a projection that never carried a list leaves the
/// stored one alone instead of erasing it.
/// </para>
/// </summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class RecipesAndSocialHydrationLossTests
{
    [Fact]
    public void Recipes_and_social_lists_survive_a_restart()
    {
        using var db = PostgresTestSchema.Create();
        string account = "phase2" + db.Suffix;
        string name = "Cook" + db.Suffix;
        int id;

        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, name, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            id = created.Value!.Id;

            Assert.True(store.TryReplaceKnownRecipes(account, id, default, [23, 42]));
            Assert.True(store.TryReplaceFriends(account, id, default, [new StoredSocial(7, "Friend")]));
            Assert.True(store.TryReplaceBlocked(account, id, default, [new StoredSocial(8, "Blocked")], blockAll: true));
        }

        // Nothing but the tables: the restart must not depend on the snapshot having been rewritten.
        using (var reopened = db.OpenStore())
        {
            var after = reopened.FindById(account, id)!;
            Assert.Equal([23, 42], after.KnownRecipes);
            Assert.Equal(7, Assert.Single(after.Friends!).ObjectId);
            Assert.Equal("Friend", after.Friends![0].Name);
            Assert.Equal(8, Assert.Single(after.Blocked!).ObjectId);
            Assert.True(after.BlockAll);
        }
    }

    [Fact]
    public void An_emptied_list_stays_empty_and_is_not_confused_with_never_saved()
    {
        using var db = PostgresTestSchema.Create();
        string account = "phase2e" + db.Suffix;
        string name = "Empty" + db.Suffix;
        int id;

        using (var store = db.OpenStore())
        {
            var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
            Assert.True(service.Register(account, "secretsecret1").Ok);
            var created = service.CreateHuman(account, name, HumanClasses.Fighter);
            Assert.True(created.Ok, created.Message);
            id = created.Value!.Id;

            Assert.True(store.TryReplaceKnownRecipes(account, id, default, [23]));
            Assert.True(store.TryReplaceFriends(account, id, default, [new StoredSocial(7, "Friend")]));

            // The player really removed everything: that is a saved empty state, not a missing one.
            Assert.True(store.TryReplaceKnownRecipes(account, id, default, []));
            Assert.True(store.TryReplaceFriends(account, id, default, []));
        }

        using var reopened = db.OpenStore();
        var after = reopened.FindById(account, id)!;
        Assert.Empty(after.KnownRecipes!);
        Assert.Empty(after.Friends!);
    }

    /// <summary>
    /// The mechanism that caused the loss: hydration used to replace the in-memory row wholesale, so a projection
    /// carrying no recipe / friend / block fields wiped what the snapshot still held. A partial projection now merges.
    /// </summary>
    [Fact]
    public void Hydrating_a_projection_without_the_lists_does_not_wipe_them()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("phase2m", "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            "phase2m", "Cook", 0, 0, 0, out var created, items: [new StoredItem(57, 1, -1, 0, 100_001)]));
        Assert.NotNull(created);

        int id = created.Id;
        Assert.True(store.TryReplaceKnownRecipes("phase2m", id, default, [23, 42]));
        Assert.True(store.TryReplaceFriends("phase2m", id, default, [new StoredSocial(7, "Friend")]));
        Assert.True(store.TryReplaceBlocked("phase2m", id, default, [new StoredSocial(8, "Blocked")], blockAll: true));

        var before = store.FindById("phase2m", id)!;

        // A projection from a writer that does not know these columns: nulls, not empty lists.
        store.HydrateCharacter(before with
        {
            KnownRecipes = null,
            Friends = null,
            Blocked = null,
            BlockAll = false,
        });

        var after = store.FindById("phase2m", id)!;
        Assert.Equal([23, 42], after.KnownRecipes);
        Assert.Single(after.Friends!);
        Assert.Single(after.Blocked!);
        Assert.True(after.BlockAll);
    }
}
