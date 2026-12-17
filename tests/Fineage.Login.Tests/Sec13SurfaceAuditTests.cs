using Fineage.Accounts;
using Fineage.Net.Host;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-13 (#1318) behavioral contracts for normalization and log redaction.</summary>
public sealed class Sec13SurfaceAuditTests
{
    static LoginService NewService(IAccountStore? store = null)
    {
        var resolved = store ?? MemoryAccountStore.InMemory();
        return new LoginService(
            resolved,
            new ZoneTicketStore(resolved, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(resolved),
            LoginServiceDependencies.Create(TimeProvider.System));
    }

    [Fact]
    public void Landing_username_is_ascii_only_and_lowercased()
    {
        Assert.Null(LandingAuth.ValidateUsername("Player_One", out string ascii));
        Assert.Equal("player_one", ascii);
        Assert.Equal("invalid_username", LandingAuth.ValidateUsername("\u0430lice", out _));
    }

    [Fact]
    public void Landing_email_accepts_unicode_local_part_without_nfkc()
    {
        const string unicodeLocal = "t\u0435st@example.com";
        Assert.Null(LandingAuth.ValidateEmail(unicodeLocal, out string canonical));
        Assert.Equal(unicodeLocal, canonical);
        Assert.Null(LandingAuth.ValidateEmail("test@example.com", out string ascii));
        Assert.Equal("test@example.com", ascii);
        Assert.NotEqual(canonical, ascii);
    }

    [Fact]
    public void Tcp_login_succeeds_when_account_has_outer_whitespace_matching_stored_name()
    {
        var service = NewService();
        Assert.True(service.Register("trimme", "trimtrimtrim").Ok);
        var login = service.Login("  trimme  ", "trimtrimtrim", LoginCliPeer.Loopback);
        Assert.True(login.Ok, login.Message);
        Assert.Equal("trimme", login.Value);
    }

    [Fact]
    public void Http_login_uses_canonical_username_before_credential_check()
    {
        var service = NewService();
        Assert.True(service.RegisterLanding("httpuser", null, "httpuserpass").Ok);
        var login = service.LoginLanding("HTTPUSER", "httpuserpass", LoginCliPeer.Loopback);
        Assert.True(login.Ok, login.Message);
        Assert.Equal("httpuser", login.Value);
    }

    [Fact]
    public void Handler_error_style_messages_scrub_password_assignments_in_logs()
    {
        string line = FineageLogging.FormatKeyValue(
            LogLevel.Information,
            "Fineage.Login",
            "log",
            ("message", "handler_error opcode=Auth: System.Exception: password=SuperSecret99 detail=ok"));

        Assert.Contains("password=[redacted]", line, StringComparison.Ordinal);
        Assert.DoesNotContain("SuperSecret99", line, StringComparison.Ordinal);
    }
}