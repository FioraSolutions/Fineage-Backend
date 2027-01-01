using Fineage.QaBots.Panel;
using Xunit;

namespace Fineage.QaBots.Tests.Panel;

public sealed class QaPanelAuthTests
{
    [Fact]
    public void Missing_bearer_is_rejected()
    {
        bool ok = QaPanelAuth.TryValidateBearer(null, "panel-token-value-123456", out string reason);
        Assert.False(ok);
        Assert.Contains("missing", reason, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Wrong_token_is_rejected_with_constant_time_compare()
    {
        bool ok = QaPanelAuth.TryValidateBearer("Bearer wrong-token", "panel-token-value-123456", out _);
        Assert.False(ok);
    }

    [Fact]
    public void Valid_bearer_accepts()
    {
        const string token = "panel-token-value-123456";
        bool ok = QaPanelAuth.TryValidateBearer($"Bearer {token}", token, out string reason);
        Assert.True(ok);
        Assert.Equal("", reason);
    }

    [Fact]
    public void Non_loopback_bind_without_token_throws()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            QaPanelAuth.ValidateStartupBind("0.0.0.0:8787", panelToken: null));
        Assert.Contains(QaPanelAuth.PanelTokenEnvironmentVariable, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Loopback_bind_allowed_without_startup_token_check()
    {
        QaPanelAuth.ValidateStartupBind("127.0.0.1:8787", panelToken: null);
    }

    [Fact]
    public void Loopback_missing_bearer_allowed_when_auth_disabled()
    {
        bool ok = QaPanelAuth.TryValidateBearer(null, "", out _, allowMissingOnLoopback: true);
        Assert.True(ok);
    }
}