using Fineage.QaBots.Reporting;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class QaServerLogGateTests
{
    [Fact]
    public void Missing_log_path_fails_gate()
    {
        var fail = QaServerLogGate.Validate(["/nonexistent/login.log"]);
        Assert.NotNull(fail);
        Assert.Contains("missing", fail!.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Error_line_fails_gate()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(path, "2026-01-01 ERR zone tick failed: boom\n");
            var fail = QaServerLogGate.Validate([path]);
            Assert.NotNull(fail);
            Assert.Contains("Error", fail!.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Unknown_startup_error_fails_gate()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(
                path,
                "2026-01-01 level=Error cat=Fineage.Zone event=log message=\"[zone] unexpected startup fault during qa gate test\"\n");
            var fail = QaServerLogGate.Validate([path]);
            Assert.NotNull(fail);
            Assert.Contains("server log gate", fail!.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Allowlisted_geo_missing_region_passes_gate()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(
                path,
                "2026-01-01 level=Error cat=Fineage.Zone event=log message=\"[geo] missing required region file(s): 16_24.l2j\"\n");
            var fail = QaServerLogGate.Validate([path]);
            Assert.Null(fail);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Allowlisted_effect_zone_missing_skill_passes_gate()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(
                path,
                "2026-01-01 level=Error cat=Fineage.Zone event=log message=\"[zone] EffectZone 'Den of Evil 4' missing skillIdLvl — effects not applied\"\n");
            var fail = QaServerLogGate.Validate([path]);
            Assert.Null(fail);
        }
        finally
        {
            File.Delete(path);
        }
    }
}