using Fineage.Accounts;
using Fineage.Accounts.Persistence;
using Fineage.Testing.Postgres;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1589: zone-runtime Postgres store and <see cref="SimulationThreadMarker"/>.</summary>
[Collection(nameof(PostgresZoneIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresSimulationThreadGuardTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_runtime_postgres_store_forbids_simulation_thread_reads()
    {
        using var db = PostgresTestSchema.Create();
        using (var login = db.OpenStore())
        {
            string account = "zsim" + db.Suffix;
            Assert.Equal(AddAccountStatus.Created, login.TryAddAccount(account, "hash", "salt", 1, null));
            Assert.Equal(CreateCharacterStatus.Ok, login.TryAddCharacter(account, "Hero", 0, 0, 0, out var created));
            Assert.NotNull(created);
            login.BackfillNormalizedFromSnapshot(forceReimport: true);
        }

        using var zoneStore = db.OpenStoreAsZoneRole();
        string probeAccount = "zsim" + db.Suffix;
        int characterId = zoneStore.ListCharactersReadOnly(probeAccount).First().Id;

        SimulationThreadMarker.Enter();
        try
        {
            Assert.Throws<InvalidOperationException>(() => zoneStore.FindById(probeAccount, characterId));
        }
        finally
        {
            SimulationThreadMarker.Exit();
        }
    }
}