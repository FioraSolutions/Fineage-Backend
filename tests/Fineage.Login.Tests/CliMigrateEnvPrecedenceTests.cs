using Fineage.Accounts;
using Fineage.Login;
using Xunit;

namespace Fineage.Login.Tests;

[CollectionDefinition(nameof(CliMigrateEnvCollection), DisableParallelization = true)]
public sealed class CliMigrateEnvCollection;

/// <summary>
/// <c>Fineage.Login migrate</c> must honor <see cref="PostgresConnectionStrings.MigrateUrlEnv"/>
/// when <c>--database</c> is not passed, even if <see cref="AccountStoreFactory.DatabaseUrlEnv"/> is set.
/// </summary>
[Collection(nameof(CliMigrateEnvCollection))]
public sealed class CliMigrateEnvPrecedenceTests
{
    const string RoleMismatch = "PostgreSQL runtime role mismatch";

    static string WriteTempCa()
    {
        string path = Path.Combine(Path.GetTempPath(), "fineage-migrate-env-ca-" + Guid.NewGuid().ToString("n") + ".crt");
        File.WriteAllText(path, "-----BEGIN CERTIFICATE-----\ntest\n-----END CERTIFICATE-----\n");
        return path;
    }

    static string LoginUrl(string ca) =>
        "Host=127.0.0.1;Port=1;Database=fineage;Username=fineage_login;Password=secret;Timeout=1;" +
        "SSL Mode=VerifyFull;Root Certificate=" + ca;

    static string MigrateUrl(string ca) =>
        "Host=127.0.0.1;Port=1;Database=fineage;Username=fineage_migrate;Password=secret;Timeout=1;" +
        "SSL Mode=VerifyFull;Root Certificate=" + ca;

    sealed class EnvSnapshot : IDisposable
    {
        readonly Dictionary<string, string?> _previous = new(StringComparer.Ordinal);

        public EnvSnapshot Set(string name, string? value)
        {
            if (!_previous.ContainsKey(name))
                _previous[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
            return this;
        }

        public void Dispose()
        {
            foreach ((string name, string? value) in _previous)
                Environment.SetEnvironmentVariable(name, value);
        }
    }

    [Fact]
    public async Task Migrate_with_runtime_and_migrate_env_uses_migrate_role_not_login()
    {
        string ca = WriteTempCa();
        var output = new StringWriter();
        var error = new StringWriter();
        using var env = new EnvSnapshot()
            .Set("FINEAGE_ENV", "production")
            .Set(AccountStoreFactory.DatabaseUrlEnv, LoginUrl(ca))
            .Set(PostgresConnectionStrings.MigrateUrlEnv, MigrateUrl(ca));
        try
        {
            int code = await Cli.RunAsync(["migrate", "--plan"], output, error);

            Assert.Equal(1, code);
            string text = error.ToString();
            Assert.DoesNotContain(RoleMismatch, text, StringComparison.Ordinal);
            Assert.Contains("migrate failed", text, StringComparison.Ordinal);
            Assert.Contains("Npgsql", text, StringComparison.Ordinal);
        }
        finally
        {
            try { File.Delete(ca); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Migrate_explicit_database_overrides_migrate_env_and_fails_role_check()
    {
        string ca = WriteTempCa();
        var output = new StringWriter();
        var error = new StringWriter();
        using var env = new EnvSnapshot()
            .Set("FINEAGE_ENV", "production")
            .Set(AccountStoreFactory.DatabaseUrlEnv, LoginUrl(ca))
            .Set(PostgresConnectionStrings.MigrateUrlEnv, MigrateUrl(ca));
        try
        {
            int code = await Cli.RunAsync(
                ["migrate", "--plan", "--database", LoginUrl(ca)],
                output,
                error);

            Assert.Equal(1, code);
            Assert.Contains(RoleMismatch, error.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            try { File.Delete(ca); } catch (IOException) { }
        }
    }

    [Fact]
    public async Task Migrate_only_runtime_env_fails_role_check()
    {
        string ca = WriteTempCa();
        var output = new StringWriter();
        var error = new StringWriter();
        using var env = new EnvSnapshot()
            .Set("FINEAGE_ENV", "production")
            .Set(AccountStoreFactory.DatabaseUrlEnv, LoginUrl(ca))
            .Set(PostgresConnectionStrings.MigrateUrlEnv, null);
        try
        {
            int code = await Cli.RunAsync(["migrate", "--plan"], output, error);

            Assert.Equal(1, code);
            Assert.Contains(RoleMismatch, error.ToString(), StringComparison.Ordinal);
        }
        finally
        {
            try { File.Delete(ca); } catch (IOException) { }
        }
    }
}