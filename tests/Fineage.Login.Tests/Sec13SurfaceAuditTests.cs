using Fineage.Accounts;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-13 (#1318) behavioral contracts for normalization and log redaction.</summary>
public sealed class Sec13SurfaceAuditTests
{
    static LoginService NewService(IAccountStore? store = null) =>
        new(
            store ?? MemoryAccountStore.InMemory(),
            new ZoneTicketStore(store ?? MemoryAccountStore.InMemory(), ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store ?? MemoryAccountStore.InMemory()));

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
        Assert.True(service.Register("trimme", "pass1").Ok);
        var login = service.Login("  trimme  ", "pass1");
        Assert.True(login.Ok, login.Message);
        Assert.Equal("trimme", login.Value);
    }

    [Fact]
    public void Http_login_uses_canonical_username_before_credential_check()
    {
        var service = NewService();
        Assert.True(service.RegisterLanding("httpuser", null, "password12").Ok);
        var login = service.LoginLanding("HTTPUSER", "password12");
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