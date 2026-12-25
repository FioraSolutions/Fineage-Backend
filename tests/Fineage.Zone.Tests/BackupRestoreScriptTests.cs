using System.Text.RegularExpressions;
using Fineage.Zone.Persistence;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #996: world subsystem state is the <c>world_state</c> table, so the backup must prove the dump holds it, and the shell
/// scripts must not go back to requiring the pre-#996 sidecar files (a backup that only works while a legacy file exists
/// would refuse every post-cutover state directory).
/// </summary>
public sealed class BackupRestoreScriptTests
{
    [Fact]
    public void Backup_script_requires_world_state_in_the_dump_and_no_legacy_sidecar()
    {
        string script = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "backup-state.sh"));
        Match block = Regex.Match(script, @"REQUIRED_SIDECARS=\((?<body>.*?)\)", RegexOptions.Singleline);
        Assert.True(block.Success, "backup-state.sh has no REQUIRED_SIDECARS array");
        Assert.Equal("", block.Groups["body"].Value.Trim());

        var tableLists = Regex.Matches(script, @"for required in (?<tables>[a-z_ ]+); do");
        Assert.NotEmpty(tableLists);
        Assert.All(tableLists, list => Assert.Contains("world_state", list.Groups["tables"].Value.Split(' ')));

        foreach (string legacy in WorldStateCatalog.All.Select(kind => kind.LegacyFileName))
        {
            Assert.DoesNotContain(legacy, script, StringComparison.Ordinal);
            Assert.DoesNotContain(legacy, File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "restore-drill.sh")), StringComparison.Ordinal);
        }

        // pg_dump rejects the project's Npgsql URL ("invalid connection option Host").
        Assert.Contains("libpq_url", script, StringComparison.Ordinal);
    }

    [Fact]
    public void Restore_drill_waits_for_postgres_tcp_before_migrate()
    {
        string drill = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "restore-drill.sh"));
        Assert.Contains("postgres-wait-tcp.sh", drill, StringComparison.Ordinal);
        Assert.Contains("migrate_with_retry", drill, StringComparison.Ordinal);
        Assert.Contains("migrate --database \"$url\"", drill, StringComparison.Ordinal);
        Assert.Contains("env -u FINEAGE_DATABASE_MIGRATE_URL", drill, StringComparison.Ordinal);
        Assert.Contains("migrate_with_retry \"$DST_URL\" \"$RUN_DIR/migrate-plan.txt\"", drill, StringComparison.Ordinal);
        Assert.DoesNotContain("migrate >/dev/null", drill, StringComparison.Ordinal);
        Assert.DoesNotContain("pg_isready", drill, StringComparison.Ordinal);
    }

    [Fact]
    public void Drill_workflow_runs_in_ci_with_rto_and_reconciler_checks()
    {
        string workflow = File.ReadAllText(
            Path.Combine(RepoRoot(), ".github", "workflows", "backup-restore-drill.yml"));
        Assert.Contains("schedule:", workflow, StringComparison.Ordinal);
        Assert.Contains("workflow_dispatch:", workflow, StringComparison.Ordinal);
        Assert.Contains("pull_request:", workflow, StringComparison.Ordinal);
        Assert.Contains("restore-drill.sh", workflow, StringComparison.Ordinal);
        Assert.Contains("upload-artifact", workflow, StringComparison.Ordinal);
        Assert.Contains("FINEAGE_DRILL_RTO_SERVICES_BUDGET_SECONDS", workflow, StringComparison.Ordinal);

        string drill = File.ReadAllText(Path.Combine(RepoRoot(), "scripts", "restore-drill.sh"));
        Assert.Contains("fineage_economy_reconcile_violations_total", drill, StringComparison.Ordinal);
        Assert.Contains("fineage_state_audit_issues_total", drill, StringComparison.Ordinal);
        Assert.Contains("state audit characters=", drill, StringComparison.Ordinal);
        Assert.Contains("errors=0", drill, StringComparison.Ordinal);
        Assert.Contains("FINEAGE_DRILL_RTO_SERVICES_BUDGET_SECONDS", drill, StringComparison.Ordinal);
        Assert.Contains("RTO exceeded:", drill, StringComparison.Ordinal);
        Assert.Contains("SSL Mode=VerifyFull", drill, StringComparison.Ordinal);
        Assert.Contains("postgres-generate-tls.sh", drill, StringComparison.Ordinal);
        Assert.Contains("FINEAGE_ZONE_ID", drill, StringComparison.Ordinal);
        int zoneIdAt = drill.IndexOf("export FINEAGE_ZONE_ID", StringComparison.Ordinal);
        int createAt = drill.IndexOf("create drillhero1", StringComparison.Ordinal);
        Assert.True(zoneIdAt >= 0 && createAt > zoneIdAt, "FINEAGE_ZONE_ID must be set before Login create");
        Assert.Contains("fineage_ensure_run_secrets", drill, StringComparison.Ordinal);
        Assert.Contains("dump_loadtest_diagnostics", drill, StringComparison.Ordinal);
        Assert.Contains("gatekeeperTravelShare: 0", drill, StringComparison.Ordinal);
        Assert.Contains("FINEAGE_ZONE_LOADTEST_TELEPORT=1", drill, StringComparison.Ordinal);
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
