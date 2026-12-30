using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Testing.Postgres;
using Npgsql;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// SEC-12: credentials live in <c>accounts</c>, not <c>store_snapshot</c>; zone clan writes must not break login.
/// </summary>
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresStoreSnapshotCredentialTests
{
    [Fact]
    public void Scrub_removes_credential_fields_from_snapshot_json()
    {
        const string json = """
            {
              "version": 1,
              "accounts": [
                {
                  "name": "alice",
                  "passwordHash": "$phc$v1$secret",
                  "passwordSalt": "salt",
                  "iterations": 10000,
                  "characters": []
                }
              ]
            }
            """;

        string scrubbed = StoreSnapshotDocument.ScrubCredentialSecrets(json);
        Assert.DoesNotContain("passwordHash", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("passwordSalt", scrubbed, StringComparison.Ordinal);
        Assert.DoesNotContain("iterations", scrubbed, StringComparison.Ordinal);
        Assert.Contains("\"name\":\"alice\"", scrubbed, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Store_snapshot_backup_never_contains_password_hash()
    {
        using var db = PostgresTestSchema.Create();
        string account = "snapscrub" + db.Suffix;
        string password = "SecretPass1!";
        string hash;
        using (var store = db.OpenStore())
        {
            (hash, string salt, int iterations) = PasswordHasher.Hash(password);
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, hash, salt, iterations, null));
        }

        string payload = db.ScalarText("SELECT payload::text FROM store_snapshot WHERE id = 1") ?? "";
        Assert.DoesNotContain("passwordHash", payload, StringComparison.Ordinal);
        Assert.DoesNotContain(hash, payload, StringComparison.Ordinal);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Legacy_snapshot_import_preserves_password_hash_when_memory_was_scrubbed_before_backfill()
    {
        using var db = PostgresTestSchema.Create();
        string account = "legacypw" + db.Suffix;
        string password = "LegacyPw1!";
        (string hash, string salt, int iterations) = PasswordHasher.Hash(password);

        using (db.OpenStore())
        {
        }

        db.Execute("DELETE FROM store_meta WHERE key = 'snapshot_imported'");
        db.Execute("DELETE FROM accounts");
        db.Execute("DELETE FROM characters");
        db.Execute("DELETE FROM store_snapshot");

        const string snapshotTemplate = """
            {
              "version": 1,
              "nextCharacterId": 2,
              "accounts": [
                {
                  "name": "{{ACCOUNT}}",
                  "passwordHash": "{{HASH}}",
                  "passwordSalt": "{{SALT}}",
                  "iterations": {{ITER}},
                  "characters": []
                }
              ]
            }
            """;
        string snapshot = snapshotTemplate
            .Replace("{{ACCOUNT}}", account, StringComparison.Ordinal)
            .Replace("{{HASH}}", hash, StringComparison.Ordinal)
            .Replace("{{SALT}}", salt, StringComparison.Ordinal)
            .Replace("{{ITER}}", iterations.ToString(), StringComparison.Ordinal);

        db.Execute(
            "INSERT INTO store_snapshot (id, version, payload) VALUES (1, 1, @payload::jsonb)",
            ("payload", snapshot));

        using (var store = db.OpenStore())
        {
            Assert.True(store.TryGetCredential(account, out var cred));
            Assert.Equal(hash, cred.PasswordHash);
            Assert.Equal(salt, cred.PasswordSalt);
            Assert.Equal(iterations, cred.Iterations);
        }

        string rowHash = db.ScalarText(
            "SELECT password_hash FROM accounts WHERE lower(name) = lower(@account)",
            ("account", account)) ?? "";
        Assert.Equal(hash, rowHash);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Account_created_after_zone_boot_and_clan_write_still_logs_in_after_login_restart()
    {
        using var db = PostgresTestSchema.Create();
        string password = "LateJoin1!";
        string zoneAccount = "late" + db.Suffix;
        string leaderName = "Leader" + db.Suffix;

        using (var loginInit = db.OpenStore())
        {
            Assert.Empty(loginInit.ListClans());
        }

        using (var zoneBoot = db.OpenStoreAsZoneRole())
        {
            Assert.Empty(zoneBoot.ListClans());
        }

        (string hash, string salt, int iterations) = PasswordHasher.Hash(password);
        int characterId;
        using (var loginStore = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, loginStore.TryAddAccount(zoneAccount, hash, salt, iterations, null));
            Assert.Equal(CreateCharacterStatus.Ok, loginStore.TryAddCharacter(
                zoneAccount,
                leaderName,
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out var created,
                level: 40));
            characterId = created!.Id;
        }

        using (var zoneStore = db.OpenStoreAsZoneRole())
        {
            var clan = zoneStore.InsertClan(
                new ClanRecord(
                    0,
                    "Clan" + db.Suffix,
                    4,
                    characterId,
                    0,
                    0,
                    0,
                    [new ClanMemberRecord(characterId, zoneAccount, leaderName, HumanClasses.Fighter, 40, 0)]),
                new CharacterClanState(zoneAccount, characterId, 0, 0, 0));
            Assert.NotNull(clan);
        }

        string payload = db.ScalarText("SELECT payload::text FROM store_snapshot WHERE id = 1") ?? "";
        Assert.DoesNotContain(hash, payload, StringComparison.Ordinal);

        using (var loginStore = db.OpenStore())
        {
            var service = new LoginService(
                loginStore,
                new ZoneTicketStore(loginStore, ZoneIdentity.Resolve()),
                WorldStatePunishments.Gate(loginStore),
                LoginServiceDependencies.Create(TimeProvider.System));
            var login = service.Login(zoneAccount, password, new System.Net.IPEndPoint(System.Net.IPAddress.Loopback, 0));
            Assert.True(login.Ok, login.Message);
        }
    }

}