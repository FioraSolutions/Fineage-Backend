using Fineage.QaBots.Reporting;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class SecretRedactionTests
{
    [Fact]
    public void Redacts_password_like_tokens()
    {
        string redacted = QaSecretRedactor.Redact("token=abcdef0123456789");
        Assert.DoesNotContain("abcdef0123456789", redacted);
        Assert.Contains("redacted", redacted);
    }
}