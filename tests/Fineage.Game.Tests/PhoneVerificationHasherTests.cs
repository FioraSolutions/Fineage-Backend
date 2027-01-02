using Fineage.Game.Verification;
using Xunit;

namespace Fineage.Game.Tests;

public sealed class PhoneVerificationHasherTests
{
    [Theory]
    [InlineData("+1 (555) 010-9999", "+15550109999")]
    [InlineData("5550109999", "5550109999")]
    public void Normalizer_accepts_common_formats(string raw, string expected)
    {
        Assert.Equal(expected, PhoneNumberNormalizer.TryNormalize(raw));
    }

    [Fact]
    public void Normalizer_rejects_too_short_numbers()
    {
        Assert.Null(PhoneNumberNormalizer.TryNormalize("12345"));
    }

    [Fact]
    public void Hasher_never_returns_same_digest_for_different_salts()
    {
        byte[] pepper = Convert.FromBase64String(Convert.ToBase64String(new byte[32]));
        var hasher = new PhoneVerificationHasher(pepper);
        const string phone = "+15550101111";
        byte[] saltA = PhoneVerificationHasher.CreateSalt();
        byte[] saltB = PhoneVerificationHasher.CreateSalt();
        byte[] hashA = hasher.HashNormalizedPhone(phone, saltA);
        byte[] hashB = hasher.HashNormalizedPhone(phone, saltB);
        Assert.False(PhoneVerificationHasher.HashEquals(hashA, hashB));
        Assert.True(PhoneVerificationHasher.HashEquals(hashA, hasher.HashNormalizedPhone(phone, saltA)));
    }
}