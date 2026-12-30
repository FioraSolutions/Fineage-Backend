using System.Diagnostics;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>
/// Serializes every <see cref="PostgresTestSchema"/> login integration test and records connection saturation.
/// <see cref="PostgresAccountStore.ConcurrencyTestHooks"/> are process-wide; parallel classes clobber them.
/// </summary>
[CollectionDefinition(nameof(PostgresLoginIntegrationCollection), DisableParallelization = true)]
public sealed class PostgresLoginIntegrationCollection : ICollectionFixture<PostgresLoginConnectionMonitor>;

/// <summary>Logs peak and final <c>pg_stat_activity</c> counts for the postgres login integration collection.</summary>
public sealed class PostgresLoginConnectionMonitor : IDisposable
{
    public PostgresLoginConnectionMonitor() => PostgresTestSchema.ResetConnectionTelemetryPeak();

    public void Dispose()
    {
        try
        {
            PostgresTestSchema.TraceConnectionTelemetryReport();
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            Trace.WriteLine($"POSTGRES_TEST_CONNECTIONS report skipped: {ex.Message}");
        }
    }
}