using Fineage.QaBots.Reporting;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class SecretRedactionTests
{
    /// <summary>32-byte-ish hex built at runtime so gitleaks never sees a static api-key-shaped literal.</summary>
    static string DummyLongHex() =>
        string.Concat("0123456789", "abcdef", "0123456789", "abcdef");

    static string DummyBearerHex() =>
        string.Concat("deadbeef", "0123456789", "abcdef", "0123456789");

    [Fact]
    public void Redacts_password_like_tokens()
    {
        string redacted = QaSecretRedactor.Redact("password=fixture-value-for-redaction-test");
        Assert.DoesNotContain("fixture-value-for-redaction-test", redacted);
        Assert.Contains("redacted", redacted);
    }

    [Fact]
    public void Redacts_token_and_ticket_in_traces()
    {
        string bearer = DummyBearerHex();
        string raw = string.Concat("handoff token=abc123ticket zone auth bearer=", bearer);
        string redacted = QaSecretRedactor.Redact(raw);
        Assert.DoesNotContain("abc123ticket", redacted);
        Assert.DoesNotContain(bearer, redacted);
        Assert.DoesNotContain("password", redacted, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Report_json_rejects_live_password_env_marker()
    {
        string json = """{"FailureSummary":"startup FINEAGE_LOGIN_LOADTEST_PASSWORD leaked"}""";
        Assert.True(QaSecretRedactor.ContainsForbiddenSecret(json));
    }

    [Fact]
    public void Trace_entry_redaction_strips_ticket_like_hex()
    {
        string ticketHex = DummyLongHex();
        string detail = string.Concat("ticket=", ticketHex);
        var entry = new QaTraceEntry(DateTimeOffset.UtcNow, "out", "ZoneAuth", detail);
        string redacted = QaSecretRedactor.Redact(entry.Detail);
        Assert.Contains("[redacted]", redacted);
        Assert.DoesNotContain(ticketHex, redacted);
    }
}