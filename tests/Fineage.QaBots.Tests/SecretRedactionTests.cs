using Fineage.QaBots.Reporting;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class SecretRedactionTests
{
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
        string raw = "handoff token=abc123ticket zone auth bearer=deadbeef0123456789abcdef0123456789";
        string redacted = QaSecretRedactor.Redact(raw);
        Assert.DoesNotContain("abc123ticket", redacted);
        Assert.DoesNotContain("deadbeef0123456789abcdef0123456789", redacted);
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
        var entry = new QaTraceEntry(DateTimeOffset.UtcNow, "out", "ZoneAuth", "ticket=0123456789abcdef0123456789abcdef");
        string redacted = QaSecretRedactor.Redact(entry.Detail);
        Assert.Contains("[redacted]", redacted);
    }
}