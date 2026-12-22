using Fineage.Accounts;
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
}