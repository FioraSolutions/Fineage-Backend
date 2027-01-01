using System.Diagnostics;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisTeleportsImportTests
{
    static string RepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "scripts", "run-local-net.sh")))
            dir = dir.Parent;
        Assert.NotNull(dir);
        return dir!.FullName;
    }

    [Fact]
    public void Teleports_json_matches_acis_pin()
    {
        string root = RepoRoot();
        using var proc = Process.Start(new ProcessStartInfo("python3", "tools/import_acis_teleports.py --check")
        {
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        });
        Assert.NotNull(proc);
        string err = proc.StandardError.ReadToEnd();
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(TimeSpan.FromMinutes(2));
        Assert.True(proc.ExitCode == 0, $"import_acis_teleports --check failed:\n{err}\n{output}");
    }
}