using System.Diagnostics;
using Fineage.Accounts;
using Fineage.Testing;
using Npgsql;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #993: systemd and <c>systemctl stop</c> send SIGTERM, not SIGINT (Ctrl+C). The Zone and Login
/// process entrypoints cancel their shutdown token on SIGTERM; this test starts the real processes
/// and checks that the zone actually saves online characters, flushes the auditable economy ledger
/// and commits the nine <c>world_state</c> documents, then exits 0.
/// </summary>
[Collection(nameof(ZoneProcessIntegrationCollection))]
[Trait("Category", "Integration")]
[Trait("Category", "Postgres")]
public sealed class SigtermShutdownTests
{
    [Fact]
    public async Task Sigterm_to_the_zone_process_saves_online_characters_flushes_the_ledger_and_commits_world_state()
    {
        // The drill creates its own database (fineage_drill_sigterm) and drops it afterwards; it never touches
        // the database FINEAGE_DATABASE_URL names.
        if (!PostgresReachable())
        {
            const string message = "PostgreSQL is not reachable. Start postgres or set FINEAGE_DATABASE_URL.";
            if (CiEnvironment.IsCi)
                throw new InvalidOperationException(message);
            throw Xunit.Sdk.SkipException.ForSkip(message);
        }

        string repo = RepoRoot();
        string script = Path.Combine(repo, "tests", "deploy", "sigterm-shutdown.test.sh");
        Assert.True(File.Exists(script), script);

        var start = new ProcessStartInfo("bash", script)
        {
            WorkingDirectory = repo,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.Environment["PATH"] = Environment.GetEnvironmentVariable("PATH");
        start.Environment["HOME"] = Environment.GetEnvironmentVariable("HOME") ?? "";
        string? url = Environment.GetEnvironmentVariable(AccountStoreFactory.DatabaseUrlEnv);
        if (!string.IsNullOrWhiteSpace(url))
            start.Environment[AccountStoreFactory.DatabaseUrlEnv] = url;
        string? sslRoot = Environment.GetEnvironmentVariable(PostgresConnectionStrings.SslRootCertEnv);
        if (!string.IsNullOrWhiteSpace(sslRoot))
            start.Environment[PostgresConnectionStrings.SslRootCertEnv] = sslRoot;
#if DEBUG
        start.Environment["FINEAGE_BUILD_CONFIGURATION"] = "Debug";
#else
        start.Environment["FINEAGE_BUILD_CONFIGURATION"] = "Release";
#endif
        start.Environment["FINEAGE_DRILL_KEEP"] = "0";
        start.Environment["FINEAGE_DRILL_NO_BUILD"] = "1";

        using var process = Process.Start(start) ?? throw new InvalidOperationException("failed to start " + script);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(5));
        Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
        Task<string> stderrTask = process.StandardError.ReadToEndAsync();
        string stdout;
        string stderr;
        try
        {
            await process.WaitForExitAsync(timeout.Token);
            stdout = await stdoutTask.WaitAsync(timeout.Token);
            stderr = await stderrTask.WaitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch { /* best effort */ }
            string partialOut = await DrainCapturedOutputAsync(stdoutTask);
            string partialErr = await DrainCapturedOutputAsync(stderrTask);
            throw new TimeoutException("sigterm-shutdown.test.sh did not finish in 5 minutes.\n" + partialOut + partialErr);
        }

        Assert.True(process.ExitCode == 0, $"SIGTERM shutdown drill exited {process.ExitCode}\n{stdout}\n{stderr}");
        Assert.Contains("PASS: SIGTERM saved the online character", stdout, StringComparison.Ordinal);
        Assert.Contains("Zone SIGTERM exit=0", stdout, StringComparison.Ordinal);
        Assert.Contains("Login SIGTERM exit=0", stdout, StringComparison.Ordinal);
    }

    static readonly TimeSpan OutputDrainGrace = TimeSpan.FromSeconds(5);

    /// <summary>After killing the process tree, give pipe readers time to flush without tying them to the exit timeout.</summary>
    static async Task<string> DrainCapturedOutputAsync(Task<string> read)
    {
        try
        {
            return await read.WaitAsync(OutputDrainGrace);
        }
        catch (TimeoutException)
        {
            return "(stdout/stderr read did not finish within drain grace)\n";
        }
    }

    static bool PostgresReachable()
    {
        try
        {
            string url = AccountStoreFactory.ResolveConnectionString();
            using var conn = new NpgsqlConnection(url);
            conn.Open();
            return true;
        }
        catch
        {
            return false;
        }
    }

    static string RepoRoot()
    {
        string? dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (File.Exists(Path.Combine(dir, "Fineage.Backend.slnx")))
                return dir;
            dir = Path.GetDirectoryName(dir);
        }

        throw new InvalidOperationException("could not locate Fineage.Backend.slnx from " + AppContext.BaseDirectory);
    }
}