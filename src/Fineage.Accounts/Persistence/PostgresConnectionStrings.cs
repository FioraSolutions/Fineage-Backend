using System.Globalization;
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
    /// Migration URL: explicit argument, then <see cref="MigrateUrlEnv"/>, then runtime URL (same user may own schema in dev).
    /// </summary>
    public static string ResolveMigrate(string? explicitUrl = null)
    {
        if (!string.IsNullOrWhiteSpace(explicitUrl))
            return explicitUrl.Trim();
        string? env = Environment.GetEnvironmentVariable(MigrateUrlEnv);
        if (!string.IsNullOrWhiteSpace(env))
            return env.Trim();
        return ResolveRuntime();
    }

    public static NpgsqlDataSource CreateDataSource(string connectionString)
    {
        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        EnforceTlsPolicy(builder);
        return NpgsqlDataSource.Create(builder.ConnectionString);
    }

    public static NpgsqlConnection OpenMigrationConnection(string connectionString)
    {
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
        if (ConnectionStringContainsTrustServerCertificate(builder.ConnectionString))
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

    static bool ConnectionStringContainsTrustServerCertificate(string connectionString) =>
        connectionString.Contains("Trust Server Certificate=true", StringComparison.OrdinalIgnoreCase);
}