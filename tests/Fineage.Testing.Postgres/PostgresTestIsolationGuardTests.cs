using Npgsql;
using Xunit;

namespace Fineage.Testing.Postgres;

/// <summary>
/// Proves the isolation contract against a live server instead of grepping test sources (a grep cannot tell a scoped
/// connection from an unscoped one, and it never sees which schema a connection actually resolved to).
/// <para>
/// Two things are checked here. First, that the fixture really hands out connections that resolve to their own schema,
/// so a mis-scoped connection fails loudly rather than writing into <c>public</c>. Second, that a plain connection
/// built from the base URL — what a test that skipped the fixture would use — is caught by the same check, and that
/// the fixture never leaves a schema behind.
/// </para>
/// </summary>
[Trait("Category", "Integration")]
public sealed class PostgresTestIsolationGuardTests
{
    [Fact]
    public void Connections_from_the_fixture_resolve_to_their_own_schema()
    {
        using var db = PostgresTestSchema.Create();
        using var conn = db.OpenConnection();

        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT current_schema(), current_setting('search_path')";
        using var reader = cmd.ExecuteReader();
        Assert.True(reader.Read());
        Assert.Equal(db.Schema, reader.GetString(0));
        Assert.Contains(db.Schema, reader.GetString(1), StringComparison.Ordinal);
        Assert.DoesNotContain("public", reader.GetString(1), StringComparison.Ordinal);
    }

    [Fact]
    public void A_connection_outside_the_fixture_is_refused_by_the_schema_check()
    {
        using var db = PostgresTestSchema.Create();
        // Exactly what a test that skipped the fixture would open: the shared URL, no search path.
        using var conn = new NpgsqlConnection(PostgresTestSchema.RequiredBaseConnectionString());
        conn.Open();

        var error = Assert.Throws<InvalidOperationException>(() => PostgresTestSchema.RequireSchema(conn, db.Schema));
        Assert.Contains("resolves to schema", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void The_schema_is_dropped_when_the_test_ends()
    {
        string schema;
        using (var db = PostgresTestSchema.Create())
        {
            schema = db.Schema;
            Assert.True(db.SchemaExists());
        }

        Assert.False(PostgresTestSchema.SchemaExists(schema));
    }

    [Fact]
    public void Leftovers_of_killed_runs_are_swept()
    {
        // A schema older than the sweep horizon stands for a run that died before Dispose (kill -9, hang dump).
        string stale;
        using (var db = PostgresTestSchema.Create())
        {
            stale = db.Schema;
        }

        // Recreated by hand so this test owns the name it inspects, with a stamp that is already old.
        string name = PostgresTestSchema.Prefix + "20200101000000_" + Guid.NewGuid().ToString("n")[..8];
        using (var baseConn = new NpgsqlConnection(PostgresTestSchema.RequiredBaseConnectionString()))
        {
            baseConn.Open();
            using var create = baseConn.CreateCommand();
            create.CommandText = $"CREATE SCHEMA {name}";
            create.ExecuteNonQuery();
        }

        int dropped = PostgresTestSchema.SweepStale(TimeSpan.FromHours(1));
        Assert.True(dropped >= 1);

        using var verify = new NpgsqlConnection(PostgresTestSchema.RequiredBaseConnectionString());
        verify.Open();
        using var exists = verify.CreateCommand();
        exists.CommandText = "SELECT count(*) FROM pg_namespace WHERE nspname = @name";
        exists.Parameters.AddWithValue("name", name);
        Assert.Equal(0L, (long)exists.ExecuteScalar()!);

        // The fresh schema this test created in the same run is untouched.
        using var live = PostgresTestSchema.Create();
        Assert.True(live.SchemaExists());
        Assert.NotEqual(stale, live.Schema);
    }
}
