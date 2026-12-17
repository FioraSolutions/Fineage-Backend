using System.Net;
using System.Security.Cryptography;
using Fineage.Accounts;
using Fineage.Accounts.Security;
using Microsoft.Extensions.Logging;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class SecurityEventLogTests
{
    static readonly byte[] TestIpKey = Convert.FromBase64String(
        Environment.GetEnvironmentVariable(SecurityEventConfiguration.IpKeyVariable)
        ?? Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));

    static readonly SecurityClientIpHasher TestHasher = new(TestIpKey);

    static readonly IPEndPoint SampleClient = new(IPAddress.Parse("203.0.113.9"), 0);

    [Fact]
    public void Missing_ip_key_throws_with_variable_name()
    {
        string? previous = Environment.GetEnvironmentVariable(SecurityEventConfiguration.IpKeyVariable);
        try
        {
            Environment.SetEnvironmentVariable(SecurityEventConfiguration.IpKeyVariable, null);
            var ex = Assert.Throws<InvalidOperationException>(SecurityEventConfiguration.ReadRequiredIpKeyBytes);
            Assert.Contains(SecurityEventConfiguration.IpKeyVariable, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(SecurityEventConfiguration.IpKeyVariable, previous);
        }
    }

    [Theory]
    [InlineData(SecurityEventKinds.AuthSuccess)]
    [InlineData(SecurityEventKinds.AuthFailure)]
    [InlineData(SecurityEventKinds.AuthRefused)]
    [InlineData(SecurityEventKinds.HandoffIssued)]
    [InlineData(SecurityEventKinds.HandoffConsumed)]
    [InlineData(SecurityEventKinds.HandoffRejected)]
    [InlineData(SecurityEventKinds.ConnectionAdmissionRejected)]
    [InlineData(SecurityEventKinds.PreAuthRejected)]
    [InlineData(SecurityEventKinds.MessageRateLimited)]
    [InlineData(SecurityEventKinds.ProtocolRejected)]
    [InlineData(SecurityEventKinds.IngressRateLimited)]
    public void Each_security_event_includes_hashed_ip_not_raw(string kind)
    {
        SecurityEvent securityEvent = kind switch
        {
            SecurityEventKinds.AuthSuccess => SecurityEvent.AuthSuccess(SecurityEventSurfaces.LoginTcp, SampleClient, "hero"),
            SecurityEventKinds.AuthFailure => SecurityEvent.AuthFailure(SecurityEventSurfaces.LoginTcp, SampleClient, "hero", "invalid_credentials"),
            SecurityEventKinds.AuthRefused => SecurityEvent.AuthRefused(SecurityEventSurfaces.LoginTcp, SampleClient, "hero", "rate_limited"),
            SecurityEventKinds.HandoffIssued => SecurityEvent.HandoffIssued(SecurityEventSurfaces.LoginTcp, SampleClient, "hero", 7),
            SecurityEventKinds.HandoffConsumed => SecurityEvent.HandoffConsumed(SecurityEventSurfaces.ZoneTcp, SampleClient, "hero", 7),
            SecurityEventKinds.HandoffRejected => SecurityEvent.HandoffRejected(SecurityEventSurfaces.ZoneTcp, SampleClient, "hero", "invalid"),
            SecurityEventKinds.ConnectionAdmissionRejected => SecurityEvent.ConnectionAdmissionRejected(
                SecurityEventSurfaces.NetHost,
                SampleClient,
                "login:ip_concurrency_limit"),
            SecurityEventKinds.PreAuthRejected => SecurityEvent.PreAuthRejected(SecurityEventSurfaces.NetHost, SampleClient, "pre_auth_bytes"),
            SecurityEventKinds.MessageRateLimited => SecurityEvent.MessageRateLimited(SecurityEventSurfaces.ZoneTcp, SampleClient, "hero"),
            SecurityEventKinds.ProtocolRejected => SecurityEvent.ProtocolRejected(SecurityEventSurfaces.ZoneTcp, SampleClient, "hero", "unknown_opcode"),
            SecurityEventKinds.IngressRateLimited => SecurityEvent.IngressRateLimited(
                SecurityEventSurfaces.LoginHttp,
                SampleClient,
                "registration",
                "rate_limited"),
            _ => throw new InvalidOperationException($"unmapped kind {kind}")
        };

        string line = SecurityEventLog.FormatKeyValueLine(securityEvent, TestHasher);
        string expectedHash = TestHasher.HashEndPoint(SampleClient);
        Assert.Contains($"event={kind}", line, StringComparison.Ordinal);
        Assert.Contains($"clientIpHash={expectedHash}", line, StringComparison.Ordinal);
        Assert.DoesNotContain("203.0.113.9", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Session_lease_refused_without_client_ip_omits_hash_field()
    {
        SecurityEvent securityEvent = SecurityEvent.SessionLeaseRefused(
            SecurityEventSurfaces.ZoneAdmin,
            "hero",
            7,
            "zone-test");
        string line = SecurityEventLog.FormatKeyValueLine(securityEvent, TestHasher);
        Assert.DoesNotContain("clientIpHash=", line, StringComparison.Ordinal);
        Assert.Contains("event=session_lease_refused", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Admin_action_without_client_ip_omits_hash_field()
    {
        SecurityEvent securityEvent = SecurityEvent.AdminAction(
            SecurityEventSurfaces.ZoneAdmin,
            "hero",
            1,
            "heal",
            "self",
            "ok");
        string line = SecurityEventLog.FormatKeyValueLine(securityEvent, TestHasher);
        Assert.DoesNotContain("clientIpHash=", line, StringComparison.Ordinal);
        Assert.Contains("event=admin_action", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Secrets_in_reason_and_detail_never_appear_in_security_log_lines()
    {
        SecurityEvent securityEvent = SecurityEvent.IngressRateLimited(
            SecurityEventSurfaces.LoginHttp,
            SampleClient,
            "registration",
            "password=SuperSecret99 token=opaque-handoff cookie=abc123");
        string line = SecurityEventLog.FormatKeyValueLine(securityEvent, TestHasher);
        Assert.Contains("password=[redacted]", line, StringComparison.Ordinal);
        Assert.Contains("token=[redacted]", line, StringComparison.Ordinal);
        Assert.Contains("cookie=[redacted]", line, StringComparison.Ordinal);
        Assert.DoesNotContain("SuperSecret99", line, StringComparison.Ordinal);
        Assert.DoesNotContain("opaque-handoff", line, StringComparison.Ordinal);
        Assert.DoesNotContain("abc123", line, StringComparison.Ordinal);
    }

    [Fact]
    public void Secret_field_names_are_dropped_from_structured_fields()
    {
        string line = FineageLogging.FormatKeyValue(
            LogLevel.Information,
            SecurityEventLog.Category,
            SecurityEventKinds.AuthFailure,
            ("surface", SecurityEventSurfaces.LoginHttp),
            ("password", "SuperSecret99"),
            ("token", "session-key"),
            ("handoff", "raw-ticket"),
            ("message", "password=SuperSecret99 token=session-key"));

        Assert.Contains("password=[redacted]", line, StringComparison.Ordinal);
        Assert.Contains("token=[redacted]", line, StringComparison.Ordinal);
        Assert.DoesNotContain("SuperSecret99", line, StringComparison.Ordinal);
        Assert.DoesNotContain("session-key", line, StringComparison.Ordinal);
        Assert.DoesNotContain("raw-ticket", line, StringComparison.Ordinal);
    }
}