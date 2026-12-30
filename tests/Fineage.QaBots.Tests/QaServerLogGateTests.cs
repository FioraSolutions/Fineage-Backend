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
    public void Dotnet_stack_frames_in_error_logs_are_ignored()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(
                path,
                """
                ts=2026-01-01 level=Error at System.Net.Sockets.Socket.AwaitableSocketAsyncEventArgs.CreateException(SocketError error, Boolean forAsyncThrow)
                """);
            Assert.Empty(QaServerLogGate.CollectDistinctErrors([path]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Error_line_fails_gate()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(
                path,
                "ts=2026-01-01 level=Error message=\"[zone] tick failed: boom\"\n");
            var fail = QaServerLogGate.Validate([path]);
            Assert.NotNull(fail);
            Assert.Contains("unallowlisted", fail!.Message, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("boom", fail.Message, StringComparison.Ordinal);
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
            Assert.Contains("unexpected startup fault", fail!.Message, StringComparison.Ordinal);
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
            Assert.Null(QaServerLogGate.Validate([path]));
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
            Assert.Null(QaServerLogGate.Validate([path]));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Allowlisted_boss_zone_missing_oust_requires_both_parts()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(
                path,
                """
                2026-01-01 level=Error cat=Fineage.Zone event=log message="[zone] BossZone 'Valakas Boss' missing oustX/oustY/oustZ"
                2026-01-01 level=Error cat=Fineage.Zone event=log message="[zone] EffectZone 'Arena' missing targetClass foo"
                """);
            var distinct = QaServerLogGate.CollectDistinctErrors([path]);
            var blocked = distinct.Where(e => !QaServerLogGate.IsAllowlisted(e.SampleMessage)).ToList();
            Assert.Single(blocked);
            Assert.Contains("missing targetClass", blocked[0].SampleMessage, StringComparison.Ordinal);
            Assert.Null(distinct.FirstOrDefault(e => e.SampleMessage.Contains("oustX", StringComparison.Ordinal) && !QaServerLogGate.IsAllowlisted(e.SampleMessage)));
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void Reports_all_unallowlisted_distinct_messages()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(
                path,
                """
                2026-01-01 level=Error cat=Fineage.Zone event=log message="[zone] fault alpha"
                2026-01-01 level=Error cat=Fineage.Zone event=log message="[zone] fault beta"
                2026-01-01 level=Error cat=Fineage.Zone event=log message="[zone] fault alpha"
                """);
            var fail = QaServerLogGate.Validate([path]);
            Assert.NotNull(fail);
            Assert.Contains("fault alpha", fail!.Message, StringComparison.Ordinal);
            Assert.Contains("fault beta", fail!.Message, StringComparison.Ordinal);
            Assert.Contains("×2", fail.Message, StringComparison.Ordinal);
        }
        finally
        {
            File.Delete(path);
        }
    }
}