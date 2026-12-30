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
}