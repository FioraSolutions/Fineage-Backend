using System.Diagnostics;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisNpcMoveSpeedCompareTests
{
    [Fact]
    public void Fixture_acis_xml_matches_npcs_json_move_fields()
    {
        string root = FindRepoRoot();
        var psi = new ProcessStartInfo
        {
            FileName = "python3",
            Arguments =
                $"\"{Path.Combine(root, "scripts", "compare_npcs_acis_move_speed.py")}\" " +
                $"--acis-dir \"{Path.Combine(root, "tests", "Fineage.Game.Tests", "Fixtures", "acis-npc-xml")}\" --check",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(30_000);
        Assert.True(proc.ExitCode == 0, $"compare script failed\nstdout:\n{output}\nstderr:\n{err}");
        Assert.Contains("\"diff_count\": 0", output);
    }

    [Fact]
    public void All_npcs_json_templates_have_positive_dex()
    {
        string root = FindRepoRoot();
        var psi = new ProcessStartInfo
        {
            FileName = "python3",
            Arguments = $"\"{Path.Combine(root, "scripts", "compare_npcs_acis_move_speed.py")}\" --audit-fineage-only",
            WorkingDirectory = root,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var proc = Process.Start(psi)!;
        proc.WaitForExit(30_000);
        Assert.Equal(0, proc.ExitCode);
    }

    static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Fineage.Backend.sln")) ||
                File.Exists(Path.Combine(dir.FullName, "AGENTS.md")))
                return dir.FullName;
            dir = dir.Parent;
        }
        throw new InvalidOperationException("repo root not found");
    }
}