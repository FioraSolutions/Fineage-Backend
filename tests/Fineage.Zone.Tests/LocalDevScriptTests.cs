using System.Diagnostics;
using System.Text.RegularExpressions;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Local dev scripts must export zone identity and migrate legacy <c>local-run-secrets.env</c> files
/// so <c>./scripts/run-local-net.sh start</c> works on machines that already have old local data.
/// </summary>
public sealed class LocalDevScriptTests
{
    [Fact]
    public void Run_local_net_exports_FINEAGE_ZONE_ID_default_zone_local()
    {
        string script = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "run-local-net.sh"));
        Assert.Equal("zone-local", DefaultExport(script, "FINEAGE_ZONE_ID"));
    }

    [Fact]
    public void Run_secrets_test_upgrades_legacy_local_run_secrets_env()
    {
        string script = Path.Combine(RepoRoot(), "tests", "scripts", "run-secrets.test.sh");
        Assert.True(File.Exists(script), script);

        var start = new ProcessStartInfo("/bin/bash", script)
        {
            WorkingDirectory = RepoRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        using var process = Process.Start(start);
        Assert.NotNull(process);
        string stdout = process!.StandardOutput.ReadToEnd();
        string stderr = process.StandardError.ReadToEnd();
        process.WaitForExit(60_000);

        Assert.True(process.ExitCode == 0, $"run-secrets.test.sh exited {process.ExitCode}\n{stdout}\n{stderr}");
        Assert.Contains("run-secrets.test.sh: OK", stdout, StringComparison.Ordinal);
    }

    /// <summary>The value of an <c>export NAME="${NAME:-default}"</c> in the run script.</summary>
    static string DefaultExport(string script, string name)
    {
        var match = Regex.Match(
            script,
            $@"export\s+{Regex.Escape(name)}=""\$\{{{Regex.Escape(name)}:?-([^}}]*)\}}""");
        Assert.True(match.Success, $"{name} default not found in scripts/run-local-net.sh");
        return match.Groups[1].Value;
    }

    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "scripts", "run-local-net.sh")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }
}