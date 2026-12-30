using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;
using Fineage.Accounts;
using Fineage.Testing;
using Npgsql;
using Xunit.Sdk;

namespace Fineage.Testing.Postgres;

/// <summary>
/// The one way a test reaches PostgreSQL: a throwaway schema of its own, dropped when the test ends.
/// <para>
/// Tests used to open the shared <c>public</c> schema of whatever database <c>FINEAGE_DATABASE_URL</c> pointed at — the
/// developer's play database included. A test that wrote a made-up row there left a permanent mark: an integration test
/// inserted an <c>economy_ledger</c> entry with an all-zero hash into the shared chain, and afterwards neither Login nor
/// Zone could boot (<c>economy ledger journal is broken at position …</c>), because the ledger replays and verifies its
/// hash chain at start-up. Test data must never land in a database a server runs on.
/// </para>
/// <para>
/// So a test only ever gets connections from here, and every connection is verified on the live server: its
/// <c>current_schema()</c> must be this schema, not <c>public</c>. That check is what makes the isolation real —
/// a connection string alone proves nothing.
/// </para>
/// <para>
/// Cleanup has to survive failure, so it does not depend on the test passing: <see cref="Dispose"/> drops the schema
/// (a throw from a failed test still disposes), every live schema is also dropped on process exit, and
/// <see cref="Create"/> sweeps schemas a killed run left behind (a hang dump or <c>kill -9</c> never reaches
/// <see cref="Dispose"/>). A schema name carries its creation time for exactly that sweep.
/// </para>
/// </summary>
public sealed class PostgresTestSchema : IDisposable
{
    /// <summary>Prefix of every schema this fixture creates; the sweep only ever touches names that match it.</summary>
    public const string Prefix = "fineage_test_";

    // Prefix + UTC creation stamp + random suffix: the stamp lets a later run tell a leftover from a live schema.
    static readonly Regex NamePattern = new(
        "^" + Prefix + @"(\d{14})_[0-9a-f]{8}$", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    static readonly HashSet<PostgresTestSchema> Live = [];
    static bool _processExitHooked;

    /// <summary>Default per-<see cref="NpgsqlDataSource"/> pool cap for login integration tests.</summary>
    public const int DefaultTestMaxPoolSize = 5;

    /// <summary>Serializes cluster-wide <c>ALTER ROLE fineage_zone</c> across parallel integration tests.</summary>
    static readonly object ZoneRolePasswordSync = new();

    readonly string _baseConnectionString;
    readonly int _maxPoolSize;
    bool _disposed;

    PostgresTestSchema(string baseConnectionString, string schema, string connectionString, int maxPoolSize)
    {
        _baseConnectionString = baseConnectionString;
        Schema = schema;
        ConnectionString = connectionString;
        _maxPoolSize = maxPoolSize;
    }

    /// <summary>Name of the throwaway schema this test owns.</summary>
    public string Schema { get; }

    /// <summary>A random tag for the account / character names a test creates, so two runs never collide on a unique key.</summary>
    public string Suffix { get; } = Guid.NewGuid().ToString("n")[..8];

    /// <summary>Whether the <c>store_snapshot</c> backup document mentions <paramref name="text"/>.</summary>
    public bool SnapshotMentions(string text) =>
        ScalarText("SELECT coalesce(payload::text, '') FROM store_snapshot WHERE id = 1")
            ?.Contains(text, StringComparison.Ordinal) == true;

    /// <summary>
    /// Scoped connection string, private on purpose: a test must not build its own <see cref="NpgsqlConnection"/> from a
    /// string and skip the live <c>search_path</c> check. Use <see cref="OpenConnection"/> and the query helpers.
    /// </summary>
    string ConnectionString { get; }

    /// <summary>
    /// Creates an empty schema, sweeps leftovers of dead runs, and fails the test with
    /// <see cref="SkipException"/> when PostgreSQL is not reachable.
    /// </summary>
    public static void ResetConnectionTelemetryPeak() => PostgresTestConnectionTelemetry.ResetPeak();

    public static void TraceConnectionTelemetryReport() =>
        PostgresTestConnectionTelemetry.TraceReport(RequiredBaseConnectionString());

    public static PostgresTestSchema Create(int maxPoolSize = DefaultTestMaxPoolSize)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxPoolSize, 1);
        string baseUrl = RequiredBaseConnectionString();
        SweepStale(baseUrl, TimeSpan.FromHours(2));

        string schema = Prefix + DateTime.UtcNow.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture)
                        + "_" + Guid.NewGuid().ToString("n")[..8];
        Execute(baseUrl, $"CREATE SCHEMA {schema}");
        var scoped = new NpgsqlConnectionStringBuilder(baseUrl)
        {
            SearchPath = schema,
            MaxPoolSize = maxPoolSize,
        }.ConnectionString;
        var db = new PostgresTestSchema(baseUrl, schema, scoped, maxPoolSize);
        HookProcessExit();
        lock (Live)
            Live.Add(db);
        PostgresTestConnectionTelemetry.Sample(baseUrl);
        return db;
    }

    /// <summary>
    /// Opens a connection to this schema and verifies the server actually resolved it: <c>current_schema()</c> must be
    /// <see cref="Schema"/>. A test cannot accidentally talk to <c>public</c> through this method.
    /// </summary>
    public NpgsqlConnection OpenConnection()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var conn = new NpgsqlConnection(ConnectionString);
        conn.Open();
        RequireSchema(conn, Schema);
        PostgresTestConnectionTelemetry.Sample(_baseConnectionString);
        return conn;
    }

    /// <summary>Opens the account store on this test's schema, applying the migrations into it.</summary>
    public PostgresAccountStore OpenStore()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        // Prove the scope before the store runs any migration: a mis-scoped store would migrate public.
        using (var probe = OpenConnection())
        {
        }

        PostgresTestConnectionTelemetry.Sample(_baseConnectionString);
        return PostgresAccountStore.Open(ConnectionString);
    }

    /// <summary>Applies SQL migrations into this schema without Login backfill (does not set <c>snapshot_imported</c>).</summary>
    public void EnsureMigrated()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var migrate = new NpgsqlConnectionStringBuilder(ConnectionString);
        PostgresConnectionStrings.EnforceTlsPolicy(migrate);
        string migrateUrl = PostgresConnectionStrings.ResolveMigrate(null, migrate.ConnectionString);
        MigrationRunner runner = MigrationRunner.CreateDefault();
        using var conn = PostgresConnectionStrings.OpenMigrationConnection(migrateUrl);
        runner.Apply(new NpgsqlMigrationDatabase(conn));
    }

    /// <summary>Opens <see cref="PostgresAccountStore"/> as the <c>fineage_zone</c> runtime role (SEC-12 integration tests).</summary>
    public PostgresAccountStore OpenStoreAsZoneRole()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var migrate = new NpgsqlConnectionStringBuilder(AccountStoreFactory.ResolveConnectionString())
        {
            SearchPath = Schema,
            MaxPoolSize = _maxPoolSize,
        };
        PostgresConnectionStrings.EnforceTlsPolicy(migrate);

        // Migrations (incl. cluster roles from 030) must run before ALTER ROLE fineage_zone; must not run Login backfill.
        EnsureMigrated();

        string password = migrate.Password ?? string.Empty;
        if (!string.IsNullOrEmpty(password))
        {
            lock (ZoneRolePasswordSync)
            {
                using var conn = OpenConnection();
                using var cmd = conn.CreateCommand();
                // ALTER ROLE does not accept bind parameters for PASSWORD in PostgreSQL.
                cmd.CommandText =
                    "ALTER ROLE fineage_zone WITH LOGIN PASSWORD '"
                    + password.Replace("'", "''", StringComparison.Ordinal)
                    + "'";
                cmd.ExecuteNonQuery();
            }
        }

        var runtime = new NpgsqlConnectionStringBuilder(migrate.ConnectionString)
        {
            Username = PostgresConnectionStrings.ZoneRuntimeRole,
            MaxPoolSize = _maxPoolSize,
        };
        PostgresTestConnectionTelemetry.Sample(_baseConnectionString);
        return PostgresAccountStore.Open(runtime.ConnectionString, migrateConnectionString: migrate.ConnectionString);
    }

    /// <summary>Runs SQL against this test's schema.</summary>
    public void Execute(string sql, params (string Name, object Value)[] parameters)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        cmd.ExecuteNonQuery();
    }

    /// <summary>A single row count on this test's schema (the assertion every store test starts with).</summary>
    public long ScalarLong(string sql, params (string Name, object Value)[] parameters)
    {
        object? value = Scalar(sql, parameters);
        return value is null or DBNull ? 0L : Convert.ToInt64(value, CultureInfo.InvariantCulture);
    }

    /// <summary>A single text value on this test's schema, or null when the query returned none.</summary>
    public string? ScalarText(string sql, params (string Name, object Value)[] parameters) =>
        Scalar(sql, parameters) as string;

    object? Scalar(string sql, params (string Name, object Value)[] parameters)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
            cmd.Parameters.AddWithValue(name, value);
        return cmd.ExecuteScalar();
    }

    /// <summary>
    /// Reads <c>current_schema()</c> off the live connection and throws unless it is <paramref name="schema"/>. This is
    /// the guard that matters: it tests the connection the server sees, not what the connection string claims.
    /// </summary>
    public static void RequireSchema(NpgsqlConnection conn, string schema)
    {
        ArgumentNullException.ThrowIfNull(conn);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT current_schema()";
        string? current = cmd.ExecuteScalar() as string;
        if (!string.Equals(current, schema, StringComparison.Ordinal))
            throw new InvalidOperationException(
                $"test connection resolves to schema '{current}' instead of its own '{schema}'; " +
                "test data would land outside the throwaway schema");
    }

    /// <summary>Whether this test's schema still exists on the server (a cleanup check).</summary>
    public bool SchemaExists() => SchemaExists(Schema);

    /// <summary>Whether a named schema exists on the server.</summary>
    public static bool SchemaExists(string schema)
    {
        using var conn = new NpgsqlConnection(RequiredBaseConnectionString());
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM pg_namespace WHERE nspname = @name";
        cmd.Parameters.AddWithValue("name", schema);
        return (long)cmd.ExecuteScalar()! > 0;
    }

    /// <summary>
    /// Drops every leftover schema of a run that never reached <see cref="Dispose"/> (a killed process, a hang dump),
    /// older than <paramref name="olderThan"/> so a concurrent run's live schemas stay. Returns how many were dropped.
    /// </summary>
    public static int SweepStale(TimeSpan olderThan)
    {
        if (olderThan < TimeSpan.Zero)
            throw new ArgumentOutOfRangeException(nameof(olderThan), olderThan, "the age must not be negative");
        return SweepStale(RequiredBaseConnectionString(), olderThan);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        lock (Live)
            Live.Remove(this);

        PostgresTestConnectionTelemetry.Sample(_baseConnectionString);

        // Never throw from Dispose: it runs while a failed assertion unwinds and must not mask that failure.
        try
        {
            Drop(_baseConnectionString, Schema);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Trace.WriteLine($"PostgresTestSchema: could not drop {Schema}, the next run sweeps it: {ex.Message}");
        }
    }

    static int SweepStale(string baseUrl, TimeSpan olderThan)
    {
        DateTime cutoff = DateTime.UtcNow - olderThan;
        int dropped = 0;
        foreach (string name in Ours(baseUrl))
        {
            if (CreatedAt(name) >= cutoff)
                continue;
            try
            {
                Drop(baseUrl, name);
                dropped++;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Trace.WriteLine($"PostgresTestSchema: sweep could not drop {name}: {ex.Message}");
            }
        }

        return dropped;
    }

    static IReadOnlyList<string> Ours(string baseUrl)
    {
        using var conn = new NpgsqlConnection(baseUrl);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT nspname FROM pg_namespace WHERE nspname LIKE @pattern ORDER BY nspname";
        cmd.Parameters.AddWithValue("pattern", Prefix.Replace("_", "\\_") + "%");
        using var reader = cmd.ExecuteReader();
        var names = new List<string>();
        while (reader.Read())
        {
            string name = reader.GetString(0);
            if (NamePattern.IsMatch(name))
                names.Add(name);
        }

        return names;
    }

    static DateTime CreatedAt(string name)
    {
        Match match = NamePattern.Match(name);
        if (!match.Success || !DateTime.TryParseExact(
                match.Groups[1].Value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out DateTime created))
            return DateTime.MinValue;
        return created;
    }

    /// <summary>
    /// Drops the schema. A store the test forgot to dispose can still hold it open, so the drop retries and, on the last
    /// attempt, ends exactly the sessions that are inside this schema — never every session on the database.
    /// </summary>
    static void Drop(string baseUrl, string schema)
    {
        for (int attempt = 1; ; attempt++)
        {
            try
            {
                using var conn = new NpgsqlConnection(baseUrl);
                conn.Open();
                using var cmd = conn.CreateCommand();
                cmd.CommandText = $"DROP SCHEMA IF EXISTS {schema} CASCADE";
                cmd.ExecuteNonQuery();
                return;
            }
            catch (PostgresException ex) when (ex.SqlState == PostgresErrorCodes.LockNotAvailable && attempt < 3)
            {
                TerminateSessionsIn(baseUrl, schema);
            }
        }
    }

    static void TerminateSessionsIn(string baseUrl, string schema)
    {
        using var conn = new NpgsqlConnection(baseUrl);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT pg_terminate_backend(pid)
            FROM pg_stat_activity
            WHERE datname = current_database()
              AND pid <> pg_backend_pid()
              AND current_schema IS NOT NULL
              AND search_path LIKE '%' || @schema || '%'
            """;
        cmd.Parameters.AddWithValue("schema", schema);
        cmd.ExecuteNonQuery();
    }

    static void HookProcessExit()
    {
        if (_processExitHooked)
            return;
        _processExitHooked = true;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            List<PostgresTestSchema> live;
            lock (Live)
                live = [.. Live];
            foreach (var db in live)
                db.Dispose();
        };
    }

    /// <summary>
    /// The database a test may reach, or <see cref="SkipException"/> when none is. Tests never read the environment
    /// themselves; this keeps the "which database" decision in one place.
    /// </summary>
    /// <summary>
    /// The unscoped connection string, for this assembly only. A test project cannot build a connection that skips the
    /// schema check: <see cref="OpenConnection"/> is the only door, and it verifies <c>current_schema()</c> on the live
    /// server first. Keeping this <c>internal</c> is what makes that structural rather than a convention.
    /// </summary>
    internal static string RequiredBaseConnectionString()
    {
        string url = AccountStoreFactory.ResolveConnectionString();
        try
        {
            var builder = new NpgsqlConnectionStringBuilder(url);
            PostgresConnectionStrings.EnforceTlsPolicy(builder);
            using var conn = new NpgsqlConnection(builder.ConnectionString);
            conn.Open();
            return builder.ConnectionString;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            string message =
                "PostgreSQL is not reachable. Start `docker compose up -d postgres` or set " +
                $"{AccountStoreFactory.DatabaseUrlEnv}. Underlying error: {ex.Message}";
            if (CiEnvironment.IsCi)
                throw new InvalidOperationException(message, ex);
            throw SkipException.ForSkip(message);
        }
    }

    static void Execute(string url, string sql)
    {
        using var conn = new NpgsqlConnection(url);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }
}
