using System.Diagnostics;

namespace Fineage.Testing.Postgres;

/// <summary>Tracks PostgreSQL <c>pg_stat_activity</c> counts for integration test runs (test harness only).</summary>
public static class PostgresTestConnectionTelemetry
{
    static int _peakConnections;

    public static int PeakConnections => Volatile.Read(ref _peakConnections);

    public static void ResetPeak() => Volatile.Write(ref _peakConnections, 0);

    /// <summary>Current backends connected to the test database (same selector CI uses for saturation checks).</summary>
    public static long CountOpenConnections(string baseConnectionString)
    {
        using var conn = new Npgsql.NpgsqlConnection(baseConnectionString);
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            """
            SELECT count(*)::bigint FROM pg_stat_activity
            WHERE datname = current_database()
            """;
        return (long)cmd.ExecuteScalar()!;
    }

    public static void Sample(string baseConnectionString)
    {
        long count = CountOpenConnections(baseConnectionString);
        if (count > int.MaxValue)
            count = int.MaxValue;
        int observed = (int)count;
        int peak;
        do
        {
            peak = Volatile.Read(ref _peakConnections);
            if (observed <= peak)
                return;
        } while (Interlocked.CompareExchange(ref _peakConnections, observed, peak) != peak);
    }

    public static string FormatReport(string baseConnectionString)
    {
        long finalCount = CountOpenConnections(baseConnectionString);
        int peak = PeakConnections;
        return $"POSTGRES_TEST_CONNECTIONS peak={peak} final={finalCount}";
    }

    internal static void TraceReport(string baseConnectionString)
    {
        Trace.WriteLine(FormatReport(baseConnectionString));
        Console.WriteLine(FormatReport(baseConnectionString));
    }
}