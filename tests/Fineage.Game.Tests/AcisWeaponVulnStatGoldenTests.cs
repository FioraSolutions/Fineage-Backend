using Fineage.Game;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class AcisWeaponVulnStatGoldenTests
{
    [Theory]
    [InlineData(4071, "bowWpnVuln", 0.9)]
    [InlineData(4276, "bowWpnVuln", 1.11)]
    [InlineData(4416, "swordWpnVuln", 1.0)]
    public void Passive_weapon_vuln_synced_from_acis_xml(int skillId, string stat, double firstMul)
    {
        var catalog = SkillStatEffectCatalog.LoadPassives();
        Assert.True(catalog.TryGet(skillId, out var row));
        var fn = Assert.Single(row.Funcs, f => f.Stat == CombatStatFromKey(stat));
        Assert.Equal('m', fn.Op);
        Assert.Equal(firstMul, fn.ValueAt(1), 4);
    }

    [Fact]
    public void Sync_acis_skill_stat_funcs_includes_weapon_vulns()
    {
        var psi = new System.Diagnostics.ProcessStartInfo
        {
            FileName = "python3",
            Arguments = "scripts/sync_acis_skill_stat_funcs.py --check",
            WorkingDirectory = AcisNpcImportTestsHelpers.RepoRoot(),
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        using var proc = System.Diagnostics.Process.Start(psi)!;
        string err = proc.StandardError.ReadToEnd();
        string stdout = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit(120_000);
        Assert.True(proc.ExitCode == 0, stdout + err);
    }

    static CombatStat CombatStatFromKey(string key) =>
        SkillStatEffectCatalog.TryCombatStatKey(key, out var stat)
            ? stat
            : throw new InvalidOperationException($"unknown stat {key}");
}