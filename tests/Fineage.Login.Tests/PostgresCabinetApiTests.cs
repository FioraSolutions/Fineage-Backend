using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Login.Cabinet;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresCabinetApiTests
{
    [Fact]
    public void Cabinet_inventory_returns_404_for_another_accounts_character()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        var service = CabinetLoginService(store);

        string suffix = db.Suffix;
        string accountA = "cabA" + suffix;
        string accountB = "cabB" + suffix;
        SeedAccountWithCharacter(store, accountA, "ChA" + suffix, out int charA);
        SeedAccountWithCharacter(store, accountB, "ChB" + suffix, out _);

        IssueWeb(service, accountB, "devB" + suffix, out string bearer, out string device);

        LoginResult<CabinetInventoryResponse> wrong = service.CabinetGetInventory(bearer, device, null, charA);
        Assert.False(wrong.Ok);
        Assert.Equal("not_found", wrong.Code);
    }

    [Fact]
    public void Cabinet_adena_counts_bag_item_57_not_warehouse_or_freight()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        var service = CabinetLoginService(store);

        string account = "cabadena" + db.Suffix;
        SeedAccountWithCharacter(store, account, "Ad" + db.Suffix, out int characterId);
        Assert.True(store.TryReplaceItems(account, characterId, default, [
            new StoredItem(57, 42, EquippedSlot: -1, ObjectId: 901_001),
        ]));
        Assert.True(store.TryReplaceWarehouse(account, characterId, default, [
            new StoredItem(57, 9000, EquippedSlot: -1, ObjectId: 901_002),
        ]));
        Assert.True(store.TryReplaceFreight(account, characterId, default, [
            new StoredItem(57, 7000, EquippedSlot: -1, ObjectId: 901_003),
        ]));

        IssueWeb(service, account, "dev-ad" + db.Suffix, out string bearer, out string device);
        LoginResult<CabinetInventoryResponse> inv = service.CabinetGetInventory(bearer, device, null, characterId);
        Assert.True(inv.Ok);
        Assert.Equal(42, inv.Value!.Adena);
        Assert.DoesNotContain(inv.Value.Items, item => item.ObjectId is 901_002 or 901_003);

        LoginResult<CabinetCharactersResponse> list = service.CabinetListCharacters(bearer, device, null);
        Assert.True(list.Ok);
        var summary = Assert.Single(list.Value!.Characters);
        Assert.Equal(42, summary.Adena);
    }

    [Fact]
    public void Cabinet_read_only_gets_do_not_purge_or_mutate_postgres_rows()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        var service = CabinetLoginService(store);

        string account = "cabro" + db.Suffix;
        SeedAccountWithCharacter(store, account, "Ro" + db.Suffix, out int characterId);

        DateTimeOffset expired = DateTimeOffset.UtcNow.AddDays(-1);
        db.Execute(
            "UPDATE characters SET delete_at = @at WHERE id = @id",
            ("at", expired),
            ("id", characterId));

        long charCountBefore = db.ScalarLong("SELECT count(*) FROM characters WHERE lower(account) = lower(@account)", ("account", account));
        long itemCountBefore = db.ScalarLong("SELECT count(*) FROM character_items WHERE character_id = @id", ("id", characterId));

        IssueWeb(service, account, "dev-ro" + db.Suffix, out string bearer, out string device);

        Parallel.For(0, 6, _ =>
        {
            Assert.True(service.CabinetListCharacters(bearer, device, null).Ok);
            Assert.True(service.CabinetGetInventory(bearer, device, null, characterId).Ok);
        });

        long charCountAfter = db.ScalarLong("SELECT count(*) FROM characters WHERE lower(account) = lower(@account)", ("account", account));
        long itemCountAfter = db.ScalarLong("SELECT count(*) FROM character_items WHERE character_id = @id", ("id", characterId));
        Assert.Equal(charCountBefore, charCountAfter);
        Assert.Equal(itemCountBefore, itemCountAfter);

        IReadOnlyList<CharacterRecord> roster = store.ListCharactersReadOnly(account);
        Assert.Contains(roster, c => c.Id == characterId);
    }

    static LoginService CabinetLoginService(PostgresAccountStore store) =>
        new(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));

    static void SeedAccountWithCharacter(
        PostgresAccountStore store,
        string account,
        string characterName,
        out int characterId)
    {
        (string hash, string salt, int iterations) = PasswordHasher.Hash("secretsecret1");
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, hash, salt, iterations, null));
        Assert.Equal(
            CreateCharacterStatus.Ok,
            store.TryAddCharacter(
                account,
                characterName,
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out CharacterRecord? created));
        characterId = created!.Id;
    }

    static void IssueWeb(LoginService service, string account, string deviceId, out string bearer, out string device)
    {
        device = deviceId;
        var login = service.LoginLandingPasswordAsync(
                account,
                "secretsecret1",
                device,
                null,
                DeviceTokenScope.Web,
                new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0))
            .GetAwaiter().GetResult();
        Assert.True(login.Ok);
        bearer = "Bearer " + login.Value!.RememberDevice!.Token;
    }
}