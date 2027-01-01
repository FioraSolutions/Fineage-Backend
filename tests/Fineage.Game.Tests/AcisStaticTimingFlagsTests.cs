using System.Diagnostics;
using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisStaticTimingFlagsTests
{
    [Fact]
    public void Skills_json_static_timing_matches_pinned_acis_xml()
    {
        string script = Path.Combine(RepoRoot(), "scripts", "sync_acis_skill_static_timing.py");
        Assert.True(File.Exists(script), script);
        using var proc = Process.Start(new ProcessStartInfo("python3", $"{script} --check")
        {
            WorkingDirectory = RepoRoot(),
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        });
        Assert.NotNull(proc);
        string err = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        Assert.True(proc.ExitCode == 0, $"{stdout}\n{err}");
    }

    static string RepoRoot()
    {
        var dir = AppContext.BaseDirectory;
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir, "Fineage.Backend.slnx")))
                return dir;
            dir = Directory.GetParent(dir)?.FullName;
        }
        throw new InvalidOperationException("repo root not found");
    }
}