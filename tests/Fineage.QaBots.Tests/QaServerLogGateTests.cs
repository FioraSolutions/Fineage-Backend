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
    public void Baseline_startup_error_ignored_when_no_new_errors()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(path, "2026-01-01 level=Error cat=Fineage.Zone message=\"[geo] missing required region file(s): 16_24.l2j\"\n");
            var baseline = QaServerLogGate.SnapshotErrorTemplates([path]);
            var fail = QaServerLogGate.Validate([path], baseline);
            Assert.Null(fail);
        }
        finally
        {
            File.Delete(path);
        }
    }

    [Fact]
    public void New_error_after_baseline_fails_gate()
    {
        string path = Path.Combine(Path.GetTempPath(), $"qa-log-gate-{Guid.NewGuid():N}.log");
        try
        {
            File.WriteAllText(path, "2026-01-01 level=Error cat=Fineage.Zone message=\"[geo] missing required region file(s): 16_24.l2j\"\n");
            var baseline = QaServerLogGate.SnapshotErrorTemplates([path]);
            File.AppendAllText(path, "2026-01-01 level=Error cat=Fineage.Zone message=\"combat tick blew up during qa\"\n");
            var fail = QaServerLogGate.Validate([path], baseline);
            Assert.NotNull(fail);
            Assert.Contains("new Error", fail!.Message, StringComparison.OrdinalIgnoreCase);
        }
        finally
        {
            File.Delete(path);
        }
    }
}