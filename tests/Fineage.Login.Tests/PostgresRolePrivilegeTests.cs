using Fineage.Accounts;
using Fineage.Game;
using Fineage.Testing.Postgres;
using Npgsql;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-12 (#1317): least-privilege PostgreSQL roles and SECURITY DEFINER ticket consumption.</summary>
public sealed class PostgresRolePrivilegeTests
{
    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_role_cannot_read_password_hash_but_can_execute_consume_function()
    {
        using var db = PostgresTestSchema.Create();
        string account = "sec12" + db.Suffix;
        string zoneId = ZoneIdentity.Resolve();
        byte[] hash;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account,
                "Z" + db.Suffix,
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out var created));
            string token = ZoneTickets.IssueToken();
            hash = ZoneTickets.HashToken(token);
            using var conn = db.OpenConnection();
            using var tx = conn.BeginTransaction();
            NormalizedStoreWriter.IssueZoneTicket(conn, tx, hash, account, created!.Id, zoneId);
            tx.Commit();
        }

        using (var conn = db.OpenConnection())
        using (var deny = conn.CreateCommand())
        {
            deny.CommandText = "SET ROLE fineage_zone";
            deny.ExecuteNonQuery();
            using var probe = conn.CreateCommand();
            probe.CommandText = "SELECT password_hash FROM accounts LIMIT 1";
            var denied = Assert.Throws<PostgresException>(probe.ExecuteScalar);
            Assert.Equal("42501", denied.SqlState);
        }

        using (var conn = db.OpenConnection())
        using (var role = conn.CreateCommand())
        {
            role.CommandText = "SET ROLE fineage_zone";
            role.ExecuteNonQuery();
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                SELECT outcome FROM fineage_consume_zone_ticket(@hash, @account, @zone)
                """;
            cmd.Parameters.AddWithValue("hash", hash);
            cmd.Parameters.AddWithValue("account", account);
            cmd.Parameters.AddWithValue("zone", zoneId);
            Assert.Equal("ok", cmd.ExecuteScalar() as string);
        }

        Assert.Equal(1, db.ScalarLong(
            "SELECT count(*) FROM zone_tickets WHERE consumed_at IS NOT NULL AND lower(account_id) = lower(@account)",
            ("account", account)));
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_role_has_no_direct_zone_tickets_table_privilege()
    {
        using var db = PostgresTestSchema.Create();
        using (var store = db.OpenStore())
        {
        }

        using var conn = db.OpenConnection();
        using (var set = conn.CreateCommand())
        {
            set.CommandText = "SET ROLE fineage_zone";
            set.ExecuteNonQuery();
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM zone_tickets LIMIT 1";
        var denied = Assert.Throws<PostgresException>(cmd.ExecuteScalar);
        Assert.Equal("42501", denied.SqlState);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_role_can_list_all_characters_and_hydrate_without_reading_password_columns()
    {
        using var db = PostgresTestSchema.Create();
        string account = "sec12list" + db.Suffix;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, "z@example.com"));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account,
                "Hydrate" + db.Suffix,
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out _));
        }

        using var zoneStore = OpenStoreAsZoneRole(db);
        IReadOnlyList<CharacterRecord> characters = zoneStore.ListAllCharacters();
        Assert.Single(characters);
        Assert.Equal(account, characters[0].Account, StringComparer.OrdinalIgnoreCase);

        using var conn = db.OpenConnection();
        using (var set = conn.CreateCommand())
        {
            set.CommandText = "SET ROLE fineage_zone";
            set.ExecuteNonQuery();
        }

        using var probe = conn.CreateCommand();
        probe.CommandText = "SELECT password_hash FROM accounts WHERE lower(name) = lower(@account)";
        probe.Parameters.AddWithValue("account", account);
        var denied = Assert.Throws<PostgresException>(probe.ExecuteScalar);
        Assert.Equal("42501", denied.SqlState);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_role_cannot_read_store_snapshot()
    {
        using var db = PostgresTestSchema.Create();
        using (var store = db.OpenStore())
        {
        }

        using var conn = db.OpenConnection();
        using (var set = conn.CreateCommand())
        {
            set.CommandText = "SET ROLE fineage_zone";
            set.ExecuteNonQuery();
        }

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT payload::text FROM store_snapshot WHERE id = 1";
        var denied = Assert.Throws<PostgresException>(cmd.ExecuteScalar);
        Assert.Equal("42501", denied.SqlState);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public void Zone_role_can_reserve_item_object_ids_and_bump_item_object_id_seq()
    {
        using var db = PostgresTestSchema.Create();
        string account = "sec12seq" + db.Suffix;
        using (var store = db.OpenStore())
        {
            Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "hash", "salt", 10_000, null));
            Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
                account,
                "Seq" + db.Suffix,
                HumanClasses.Fighter,
                HumanClasses.RaceHuman,
                HumanClasses.SexMale,
                out _));
        }

        int before = (int)db.ScalarLong("SELECT last_value FROM item_object_id_seq");
        using var zoneStore = OpenStoreAsZoneRole(db);
        int first = zoneStore.ReserveItemObjectIds(3);
        Assert.True(first >= PlayerInventory.FirstObjectId);
        long after = db.ScalarLong("SELECT last_value FROM item_object_id_seq");
        Assert.True(after >= before);
    }

    static PostgresAccountStore OpenStoreAsZoneRole(PostgresTestSchema db)
    {
        var migrate = new NpgsqlConnectionStringBuilder(AccountStoreFactory.ResolveConnectionString());
        PostgresConnectionStrings.EnforceTlsPolicy(migrate);
        migrate.SearchPath = db.Schema;
        string password = migrate.Password ?? string.Empty;
        if (!string.IsNullOrEmpty(password))
        {
            db.Execute(
                """
                DO $set$
                BEGIN
                  EXECUTE format('ALTER ROLE fineage_zone WITH LOGIN PASSWORD %L', @password);
                END
                $set$;
                """,
                ("password", password));
        }

        var runtime = new NpgsqlConnectionStringBuilder(migrate.ConnectionString)
        {
            Username = PostgresConnectionStrings.ZoneRuntimeRole,
        };
        return PostgresAccountStore.Open(runtime.ConnectionString, migrateConnectionString: migrate.ConnectionString);
    }
}