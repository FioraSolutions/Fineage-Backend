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
}