using System.Diagnostics;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Zone.Tests;

[CollectionDefinition(nameof(PostgresZoneIntegrationCollection), DisableParallelization = true)]
public sealed class PostgresZoneIntegrationCollection : ICollectionFixture<PostgresZoneConnectionMonitor>;

public sealed class PostgresZoneConnectionMonitor : IDisposable
{
    public PostgresZoneConnectionMonitor() => PostgresTestSchema.ResetConnectionTelemetryPeak();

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