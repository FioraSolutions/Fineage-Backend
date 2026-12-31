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
    public void Run_local_net_exports_login_http_security_defaults_for_port_5080()
    {
        string script = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "run-local-net.sh"));
        Assert.Equal(
            "http://127.0.0.1:5080,http://localhost:5080",
            DefaultExport(script, "FINEAGE_HTTP_ALLOWED_ORIGINS"));
        Assert.Equal("127.0.0.0/8,::1/128", DefaultExport(script, "FINEAGE_HTTP_TRUSTED_PROXIES"));
    }

    [Fact]
    public void Run_local_net_env_test_pins_http_and_zone_exports()
    {
        RunShellTest("tests/scripts/run-local-net-env.test.sh");
    }

    [Fact]
    public void Run_secrets_test_upgrades_legacy_local_run_secrets_env()
    {
        RunShellTest("tests/scripts/run-secrets.test.sh");
    }

    [Fact]
    public void Postgres_wait_tcp_test_pins_host_tcp_probe_contract()
    {
        RunShellTest("tests/scripts/postgres-wait-tcp.test.sh");
    }

    [Fact]
    public void Free_ports_test_allocates_six_distinct_ephemeral_ports()
    {
        RunShellTest("tests/scripts/free-ports.test.sh");
    }

    static void RunShellTest(string relativePath)
    {
        string script = Path.Combine(RepoRoot(), relativePath);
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

        Assert.True(process.ExitCode == 0, $"{relativePath} exited {process.ExitCode}\n{stdout}\n{stderr}");
        Assert.Contains(": OK", stdout, StringComparison.Ordinal);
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