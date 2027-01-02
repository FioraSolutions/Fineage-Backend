using System.Security.Cryptography;
using System.Text;

namespace Fineage.Game.Verification;

/// <summary>
/// Salted, peppered HMAC-SHA256 over normalized phone bytes. Pepper lives outside the database (<see cref="AccountVerificationSettings.PhoneHashKeyVariable"/>).
/// </summary>
public sealed class PhoneVerificationHasher
{
    readonly byte[] _pepper;

    public PhoneVerificationHasher(byte[] pepper)
    {
        ArgumentNullException.ThrowIfNull(pepper);
        if (pepper.Length < AccountVerificationSettings.MinPhoneHashKeyBytes)
        {
            throw new ArgumentOutOfRangeException(
                nameof(pepper),
                pepper.Length,
                $"Phone hash pepper must be at least {AccountVerificationSettings.MinPhoneHashKeyBytes} bytes.");
        }

        _pepper = pepper.ToArray();
    }

    public static PhoneVerificationHasher LoadRequiredFromEnvironment() =>
        new(AccountVerificationSettings.ReadRequiredPhoneHashKeyBytes());

    public static byte[] CreateSalt() => RandomNumberGenerator.GetBytes(AccountVerificationSettings.PhoneSaltBytes);

    public byte[] HashNormalizedPhone(string normalizedPhone, ReadOnlySpan<byte> salt)
    {
        if (string.IsNullOrEmpty(normalizedPhone))
            throw new ArgumentException("normalized phone is required", nameof(normalizedPhone));
        if (salt.Length != AccountVerificationSettings.PhoneSaltBytes)
        {
            throw new ArgumentException(
                $"phone salt must be {AccountVerificationSettings.PhoneSaltBytes} bytes",
                nameof(salt));
        }

        byte[] phoneBytes = Encoding.UTF8.GetBytes(normalizedPhone);
        var payload = new byte[salt.Length + phoneBytes.Length];
        salt.CopyTo(payload);
        phoneBytes.CopyTo(payload.AsSpan(salt.Length));
        return HMACSHA256.HashData(_pepper, payload);
    }

    public static bool HashEquals(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        if (left.Length != right.Length)
            return false;
        return CryptographicOperations.FixedTimeEquals(left, right);
    }
}