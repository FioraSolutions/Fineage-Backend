using Xunit;

namespace Fineage.Game.Tests;

public sealed class BeastShotDataScriptTests
{
    [Fact]
    public void Gen_npc_beast_shot_counts_self_test_passes()
    {
        string repo = DebuffLandGuaranteedRegistryTests.FindRepoRoot();
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/gen_npc_beast_shot_counts.py --self-test",
            WorkingDirectory = repo,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30_000);
        Assert.True(proc.ExitCode == 0, stdout + err);
    }

    [Fact]
    public void Import_summon_beast_shots_self_test_passes()
    {
        string repo = DebuffLandGuaranteedRegistryTests.FindRepoRoot();
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "tools/import_summon_beast_shots.py --self-test",
            WorkingDirectory = repo,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30_000);
        Assert.True(proc.ExitCode == 0, stdout + err);
    }
}