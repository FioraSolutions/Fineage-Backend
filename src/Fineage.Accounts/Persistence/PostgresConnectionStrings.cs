using Npgsql;

namespace Fineage.Accounts;

/// <summary>
/// Shared PostgreSQL connection policy (SEC-12 #1317): VerifyFull TLS, no trust-server bypass,
/// and runtime role names for Login vs Zone boot.
/// </summary>
public static class PostgresConnectionStrings
{
    public const string MigrateUrlEnv = "FINEAGE_DATABASE_MIGRATE_URL";
    public const string SslRootCertEnv = "FINEAGE_DATABASE_SSL_ROOT_CERT";

    public const string LoginRuntimeRole = "fineage_login";
    public const string ZoneRuntimeRole = "fineage_zone";
    public const string MigrateRole = "fineage_migrate";

    public enum ProcessRole
    {
        Login,
        Zone,
        Migrate,
    }

    /// <summary>Runtime URL: explicit argument, then <see cref="AccountStoreFactory.DatabaseUrlEnv"/>.</summary>
    public static string ResolveRuntime(string? explicitUrl = null) =>
        AccountStoreFactory.ResolveConnectionString(explicitUrl);

    /// <summary>
    /// Migration URL: explicit argument, then <see cref="MigrateUrlEnv"/> when it targets the same
    /// <c>search_path</c> as <paramref name="runtimeConnectionString"/>, then that runtime URL
    /// (isolated test schemas), then <see cref="ResolveRuntime"/>.
    /// </summary>
    public static string ResolveMigrate(string? explicitUrl = null, string? runtimeConnectionString = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitUrl))
            return explicitUrl.Trim();

        string? env = Environment.GetEnvironmentVariable(MigrateUrlEnv);
        if (!string.IsNullOrWhiteSpace(env)
            && !MigrateEnvTargetsDifferentSearchPath(env.Trim(), runtimeConnectionString))
        {
            return env.Trim();
        }

        if (!string.IsNullOrWhiteSpace(runtimeConnectionString))
            return runtimeConnectionString.Trim();

        if (!string.IsNullOrWhiteSpace(env))
            return env.Trim();

        return ResolveRuntime();
    }

    static bool MigrateEnvTargetsDifferentSearchPath(string migrateEnvUrl, string? runtimeConnectionString)
    {
        if (string.IsNullOrWhiteSpace(runtimeConnectionString))
            return false;

        string runtimePath = EffectiveSearchPath(new NpgsqlConnectionStringBuilder(runtimeConnectionString));
        if (string.IsNullOrWhiteSpace(runtimePath))
            return false;

        string migratePath = EffectiveSearchPath(new NpgsqlConnectionStringBuilder(migrateEnvUrl));
        return !runtimePath.Equals(migratePath, StringComparison.Ordinal);
    }

    static string EffectiveSearchPath(NpgsqlConnectionStringBuilder builder)
    {
        string? path = builder.SearchPath;
        return string.IsNullOrWhiteSpace(path) ? "public" : path.Trim();
    }

    public static NpgsqlDataSource CreateDataSource(string connectionString)
    {
        RejectTrustServerCertificateInRawConnectionString(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        EnforceTlsPolicy(builder);
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }

    public static NpgsqlConnection OpenMigrationConnection(string connectionString)
    {
        RejectTrustServerCertificateInRawConnectionString(connectionString);
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        EnforceTlsPolicy(builder);
        var conn = new NpgsqlConnection(builder.ConnectionString);
        conn.Open();
        return conn;
    }

    /// <summary>Fail-closed runtime role check for Login / Zone server boot (not used by tests that inject stores).</summary>
    public static void EnsureProcessRole(string connectionString, ProcessRole role)
    {
        string expected = role switch
        {
            ProcessRole.Login => LoginRuntimeRole,
            ProcessRole.Zone => ZoneRuntimeRole,
            ProcessRole.Migrate => MigrateRole,
            _ => throw new ArgumentOutOfRangeException(nameof(role)),
        };
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        string user = builder.Username ?? string.Empty;
        if (user.Equals(expected, StringComparison.Ordinal))
            return;

        if (user.Equals("fineage", StringComparison.Ordinal))
        {
            string? env = Environment.GetEnvironmentVariable("FINEAGE_ENV");
            if (string.Equals(env, "production", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException(
                    "PostgreSQL bootstrap user 'fineage' must not be used when FINEAGE_ENV=production. " +
                    $"Use Username={expected} from docs/security/postgres-privileges.md.");
            }

            return;
        }

        throw new InvalidOperationException(
            $"PostgreSQL runtime role mismatch: process expects Username={expected} but connection string has Username={user}. " +
            $"Use role-specific credentials from docs/security/postgres-privileges.md ({AccountStoreFactory.DatabaseUrlEnv}).");
    }

    public static void EnforceTlsPolicy(NpgsqlConnectionStringBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        if (TrustServerCertificateEnabled(builder))
        {
            throw new InvalidOperationException(
                "PostgreSQL Trust Server Certificate must not be enabled; use SslMode=VerifyFull with a trusted Root Certificate.");
        }

        string? rootCert = builder.RootCertificate;
        if (string.IsNullOrWhiteSpace(rootCert))
        {
            string? fromEnv = Environment.GetEnvironmentVariable(SslRootCertEnv);
            if (!string.IsNullOrWhiteSpace(fromEnv))
                builder.RootCertificate = fromEnv.Trim();
        }

        if (builder.SslMode != SslMode.VerifyFull)
        {
            throw new InvalidOperationException(
                "PostgreSQL connections must use SslMode=VerifyFull. " +
                $"Set \"SSL Mode=VerifyFull\" in {AccountStoreFactory.DatabaseUrlEnv} " +
                $"and provide Root Certificate= path or {SslRootCertEnv}. " +
                $"Current SslMode={builder.SslMode.ToString()}.");
        }

        if (string.IsNullOrWhiteSpace(builder.RootCertificate))
        {
            throw new InvalidOperationException(
                "PostgreSQL SslMode=VerifyFull requires a CA: set Root Certificate= in the connection string " +
                $"or {SslRootCertEnv}.");
        }

        if (!File.Exists(builder.RootCertificate))
        {
            throw new InvalidOperationException(
                $"PostgreSQL root certificate file not found: {builder.RootCertificate}");
        }
    }

    /// <summary>Connection string with password stripped, safe for logs.</summary>
    public static string Describe(string connectionString) => AccountStoreFactory.DescribeConnection(connectionString);

    static bool TrustServerCertificateEnabled(NpgsqlConnectionStringBuilder builder)
    {
#pragma warning disable CS0618 // Npgsql still parses TrustServerCertificate=* from the connection string.
        return builder.TrustServerCertificate;
#pragma warning restore CS0618
    }

    /// <summary>
    /// Npgsql rejects some truthy spellings (e.g. <c>TrustServerCertificate=1</c>) at parse time;
    /// scan the raw string so bypass attempts still fail with TLS policy, not a generic parse error.
    /// </summary>
    static void RejectTrustServerCertificateInRawConnectionString(string connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
            return;

        foreach (string segment in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            int eq = segment.IndexOf('=');
            if (eq <= 0)
                continue;

            string key = segment[..eq].Trim();
            if (!IsTrustServerCertificateKey(key))
                continue;

            string value = segment[(eq + 1)..].Trim();
            if (IsTruthyConnectionStringValue(value))
            {
                throw new InvalidOperationException(
                    "PostgreSQL Trust Server Certificate must not be enabled; use SslMode=VerifyFull with a trusted Root Certificate.");
            }
        }
    }

    static bool IsTrustServerCertificateKey(string key) =>
        key.Equals("Trust Server Certificate", StringComparison.OrdinalIgnoreCase)
        || key.Equals("TrustServerCertificate", StringComparison.OrdinalIgnoreCase);

    static bool IsTruthyConnectionStringValue(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;
        return value.Equals("true", StringComparison.OrdinalIgnoreCase)
            || value.Equals("1", StringComparison.OrdinalIgnoreCase)
            || value.Equals("yes", StringComparison.OrdinalIgnoreCase)
            || value.Equals("on", StringComparison.OrdinalIgnoreCase);
    }
}