using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisStatFuncOrderTests
{
    [Fact]
    public void Check_acis_stat_func_order_passes()
    {
        string repo = AcisNpcImportTestsHelpers.RepoRoot();
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/check_acis_stat_func_order.py",
            WorkingDirectory = repo,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(60_000);
        Assert.True(proc.ExitCode == 0, stdout + err);
        Assert.Contains("STATS_NEED_ORDERED_FOLD", stdout);
    }
}