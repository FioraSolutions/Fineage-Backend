using Fineage.Accounts;
using Fineage.Accounts.Persistence;
using Fineage.Game.Economy;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>#1589: durable store pool opens throw on the simulation thread marker.</summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresSimulationThreadGuardTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Hot_postgres_paths_forbid_simulation_thread_access()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        string account = "sim" + db.Suffix;
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            account, "Hero", 0, 0, 0, out var created, items: [new StoredItem(57, 1, -1, 0, 100_001)]));
        Assert.NotNull(created);

        AccountsSimulationThreadGuard.Enter();
        try
        {
            Assert.Throws<InvalidOperationException>(() => store.FindById(account, created.Id));
            Assert.Throws<InvalidOperationException>(() => store.GetLanguage(account));
            Assert.Throws<InvalidOperationException>(() => store.CommitEconomy([], []));
            var fence = new AccountSessionFence(Guid.NewGuid(), 1);
            Assert.Throws<InvalidOperationException>(() =>
                store.TryRefreshAccountSessionLease(account, fence));
        }
        finally
        {
            AccountsSimulationThreadGuard.Exit();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Open_store_succeeds_while_simulation_marker_active()
    {
        AccountsSimulationThreadGuard.Enter();
        try
        {
            using var db = PostgresTestSchema.Create();
            using var store = db.OpenStore();
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("boot" + db.Suffix, "hash", "salt", 1, null));
        }
        finally
        {
            AccountsSimulationThreadGuard.Exit();
        }
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Hot_postgres_paths_allow_worker_thread_access()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        string account = "worker" + db.Suffix;
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(account, "Hero", 0, 0, 0, out var created));
        Assert.NotNull(created);

        CharacterRecord? read = await Task.Run(() => store.FindById(account, created.Id));
        Assert.NotNull(read);
    }
}