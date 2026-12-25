using Fineage.Accounts;
using Npgsql;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-12 (#1317): PostgreSQL TLS VerifyFull enforcement on the shared connection path.</summary>
[Collection(nameof(CliMigrateEnvCollection))]
public sealed class PostgresConnectionStringTests
{
    static readonly string SampleCa = WriteTempCa();

    static string WriteTempCa()
    {
        string path = Path.Combine(Path.GetTempPath(), "fineage-pg-test-ca-" + Guid.NewGuid().ToString("n") + ".crt");
        File.WriteAllText(path, "-----BEGIN CERTIFICATE-----\nMIIBkTCB+wIJAKHBfpz8\n-----END CERTIFICATE-----\n");
        return path;
    }

    [Fact]
    public void Missing_ssl_mode_throws_before_connect()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            PostgresConnectionStrings.CreateDataSource(
                "Host=127.0.0.1;Database=fineage;Username=fineage;Password=x;Root Certificate=" + SampleCa));
        Assert.Contains("VerifyFull", ex.Message, StringComparison.Ordinal);
        Assert.Contains(AccountStoreFactory.DatabaseUrlEnv, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Trust Server Certificate=true")]
    [InlineData("TrustServerCertificate=true")]
    [InlineData("TrustServerCertificate=1")]
    public void Trust_server_certificate_is_rejected(string trustKeyword)
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            PostgresConnectionStrings.CreateDataSource(
                $"Host=127.0.0.1;Database=fineage;Username=fineage;Password=x;SSL Mode=VerifyFull;{trustKeyword};Root Certificate={SampleCa}"));
        Assert.Contains("Trust Server Certificate", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Verify_full_without_root_certificate_throws()
    {
        string? previousCert = Environment.GetEnvironmentVariable(PostgresConnectionStrings.SslRootCertEnv);
        try
        {
            Environment.SetEnvironmentVariable(PostgresConnectionStrings.SslRootCertEnv, null);
            var ex = Assert.Throws<InvalidOperationException>(() =>
                PostgresConnectionStrings.CreateDataSource(
                    "Host=127.0.0.1;Database=fineage;Username=fineage;Password=x;SSL Mode=VerifyFull"));
            Assert.Contains("Root Certificate", ex.Message, StringComparison.Ordinal);
            Assert.Contains(PostgresConnectionStrings.SslRootCertEnv, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(PostgresConnectionStrings.SslRootCertEnv, previousCert);
        }
    }

    [Fact]
    public void Production_bootstrap_user_fineage_is_rejected()
    {
        string? previous = Environment.GetEnvironmentVariable("FINEAGE_ENV");
        try
        {
            Environment.SetEnvironmentVariable("FINEAGE_ENV", "production");
            var ex = Assert.Throws<InvalidOperationException>(() =>
                PostgresConnectionStrings.EnsureProcessRole(
                    "Host=db;Username=fineage;Password=x;SSL Mode=VerifyFull;Root Certificate=" + SampleCa,
                    PostgresConnectionStrings.ProcessRole.Login));
            Assert.Contains("fineage_login", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_ENV", previous);
        }
    }

    [Fact]
    public void ResolveMigrate_follows_runtime_search_path_when_env_migrate_targets_public()
    {
        string? previousMigrate = Environment.GetEnvironmentVariable(PostgresConnectionStrings.MigrateUrlEnv);
        try
        {
            Environment.SetEnvironmentVariable(
                PostgresConnectionStrings.MigrateUrlEnv,
                "Host=127.0.0.1;Database=fineage;Username=fineage;Password=x;SSL Mode=VerifyFull;Root Certificate=" + SampleCa);
            string runtime =
                "Host=127.0.0.1;Database=fineage;Username=fineage;Password=x;SSL Mode=VerifyFull;Root Certificate="
                + SampleCa
                + ";Search Path=fineage_test_20260101120000_abcd1234";
            Assert.Equal(runtime, PostgresConnectionStrings.ResolveMigrate(null, runtime));
        }
        finally
        {
            Environment.SetEnvironmentVariable(PostgresConnectionStrings.MigrateUrlEnv, previousMigrate);
        }
    }

    [Fact]
    public void Ssl_root_cert_env_is_honored_when_url_omits_root_certificate()
    {
        string? previous = Environment.GetEnvironmentVariable(PostgresConnectionStrings.SslRootCertEnv);
        try
        {
            Environment.SetEnvironmentVariable(PostgresConnectionStrings.SslRootCertEnv, SampleCa);
            var builder = new NpgsqlConnectionStringBuilder(
                "Host=127.0.0.1;Database=fineage;Username=fineage;Password=x;SSL Mode=VerifyFull");
            PostgresConnectionStrings.EnforceTlsPolicy(builder);
            Assert.Equal(SampleCa, builder.RootCertificate);
        }
        finally
        {
            Environment.SetEnvironmentVariable(PostgresConnectionStrings.SslRootCertEnv, previous);
        }
    }
}