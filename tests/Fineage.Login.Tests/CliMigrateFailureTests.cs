using Fineage.Accounts;
using Fineage.Login;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// Migrate failures must name the underlying exception chain, not only the outer message
/// (backup-restore-drill #1216 diagnosability).
/// </summary>
[Collection(nameof(CliMigrateEnvCollection))]
public sealed class CliMigrateFailureTests
{
    [Fact]
    public async Task Migrate_unreachable_database_reports_exception_chain()
    {
        string? previousDb = Environment.GetEnvironmentVariable(AccountStoreFactory.DatabaseUrlEnv);
        string? previousMigrate = Environment.GetEnvironmentVariable(PostgresConnectionStrings.MigrateUrlEnv);
        string ca = Path.Combine(Path.GetTempPath(), "fineage-migrate-cli-ca-" + Guid.NewGuid().ToString("n") + ".crt");
        File.WriteAllText(ca, "-----BEGIN CERTIFICATE-----\ntest\n-----END CERTIFICATE-----\n");
        var output = new StringWriter();
        var error = new StringWriter();
        try
        {
            Environment.SetEnvironmentVariable(PostgresConnectionStrings.MigrateUrlEnv, null);
            // Must satisfy EnforceTlsPolicy so OpenMigrationConnection reaches Npgsql on the wire.
            Environment.SetEnvironmentVariable(
                AccountStoreFactory.DatabaseUrlEnv,
                "Host=127.0.0.1;Port=1;Database=fineage;Username=fineage;Password=secret;Timeout=1;" +
                "SSL Mode=VerifyFull;Root Certificate=" + ca);
            int code = await Cli.RunAsync(["migrate", "--plan"], output, error);

            Assert.Equal(1, code);
            string text = error.ToString();
            Assert.Contains("migrate failed", text, StringComparison.Ordinal);
            Assert.Contains("Npgsql", text, StringComparison.Ordinal);
            Assert.Contains("System.", text, StringComparison.Ordinal);
            Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AccountStoreFactory.DatabaseUrlEnv, previousDb);
            Environment.SetEnvironmentVariable(PostgresConnectionStrings.MigrateUrlEnv, previousMigrate);
            try { File.Delete(ca); } catch (IOException) { }
        }
    }
}