using System.Security.Cryptography;
using System.Text;

namespace Fineage.Login;

/// <summary>
/// Game-account passwords: PBKDF2-SHA256 in PHC modular-crypt form for new hashes; legacy
/// triple (hash, salt, iterations) remains verifiable and is upgraded on login.
/// </summary>
public static class PasswordHasher
{
    public const string AlgorithmId = "pbkdf2-sha256";
    public const int FormatVersion = 1;
    public const int Iterations = 600_000;
    public const int MinLegacyIterations = 10_000;
    public const int MaxLegacyIterations = 200_000;
    public const int MinPhcIterations = 10_000;
    public const int MaxPhcIterations = 800_000;
    const int SaltBytes = 16;
    const int HashBytes = 32;

    /// <summary>
    /// Fixed PHC record for timing-safe verification when the account does not exist (KDF cost matches a real row).
    /// Salt and digest come from hashing an internal never-used password at <see cref="Iterations"/>.
    /// </summary>
    public const string DummyPhc =
        "$pbkdf2-sha256$v=1$i=600000,l=32$AQIDBAUGBwgJCgsMDQ4PEA$nOnDJzliRIHcUWlDhXjECIwe78Ee5rmfSElYx2ZMeUA";

    public static bool IsPhcCredential(string passwordHash) =>
        passwordHash.Length > 2
        && passwordHash[0] == '$'
        && passwordHash.AsSpan(1).StartsWith(AlgorithmId, StringComparison.Ordinal);

    public static (string Hash, string Salt, int Iterations) Hash(string password)
    {
        ArgumentException.ThrowIfNullOrEmpty(password);
        byte[] salt = RandomNumberGenerator.GetBytes(SaltBytes);
        byte[] hash = Derive(password, salt, Iterations);
        string phc = FormatPhc(FormatVersion, Iterations, HashBytes, salt, hash);
        return (phc, "", 0);
    }

    public static bool Verify(string password, string hash, string salt, int iterations)
    {
        if (string.IsNullOrEmpty(password) || string.IsNullOrEmpty(hash))
            return false;
        if (IsPhcCredential(hash))
            return VerifyPhc(password, hash);
        return VerifyLegacy(password, hash, salt, iterations);
    }

    public static bool NeedsRehash(string hash, string salt, int iterations)
    {
        if (!IsPhcCredential(hash))
            return true;
        if (!TryParsePhc(hash, out int version, out int iter, out int length, out _, out _))
            return true;
        return version < FormatVersion || iter < Iterations || length != HashBytes;
    }

    static bool VerifyLegacy(string password, string hash, string salt, int iterations)
    {
        if (!LegacyIterationsAllowed(iterations))
            return false;
        if (!TryDecodeBase64(hash, out byte[] expected) || !TryDecodeBase64(salt, out byte[] saltBytes))
            return false;
        if (expected.Length != HashBytes || saltBytes.Length != SaltBytes)
            return false;
        byte[] actual = Derive(password, saltBytes, iterations);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    static bool VerifyPhc(string password, string phc)
    {
        if (!TryParsePhc(phc, out int version, out int iterations, out int length, out byte[] saltBytes, out byte[] expected))
            return false;
        if (!PhcParametersAllowed(version, iterations, length) || expected.Length != length)
            return false;
        byte[] actual = Derive(password, saltBytes, iterations, length);
        return CryptographicOperations.FixedTimeEquals(actual, expected);
    }

    static bool LegacyIterationsAllowed(int iterations) =>
        iterations is >= MinLegacyIterations and <= MaxLegacyIterations;

    static bool PhcParametersAllowed(int version, int iterations, int length) =>
        version is >= 1 and <= FormatVersion
        && iterations is >= MinPhcIterations and <= MaxPhcIterations
        && length == HashBytes;

    static byte[] Derive(string password, byte[] salt, int iterations, int length = HashBytes) =>
        Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, length);

    static string FormatPhc(int version, int iterations, int length, byte[] salt, byte[] hash) =>
        $"${AlgorithmId}$v={version}$i={iterations},l={length}${Base64UrlEncode(salt)}${Base64UrlEncode(hash)}";

    static bool TryParsePhc(
        string phc,
        out int version,
        out int iterations,
        out int length,
        out byte[] salt,
        out byte[] hash)
    {
        version = 0;
        iterations = 0;
        length = 0;
        salt = [];
        hash = [];
        if (!IsPhcCredential(phc))
            return false;

        ReadOnlySpan<char> span = phc.AsSpan(1);
        if (!span.StartsWith(AlgorithmId, StringComparison.Ordinal))
            return false;
        span = span[AlgorithmId.Length..];
        if (span.Length == 0 || span[0] != '$')
            return false;
        span = span[1..];

        version = 1;
        if (span.StartsWith("v=", StringComparison.Ordinal))
        {
            int end = span.IndexOf('$');
            if (end <= 2 || !int.TryParse(span.Slice(2, end - 2), out version) || version < 0)
                return false;
            span = span[(end + 1)..];
        }

        int paramEnd = span.IndexOf('$');
        if (paramEnd <= 0)
            return false;
        if (!TryParsePhcParams(span[..paramEnd], out iterations, out length))
            return false;
        if (!PhcParametersAllowed(version, iterations, length))
            return false;

        span = span[(paramEnd + 1)..];
        int saltEnd = span.IndexOf('$');
        if (saltEnd <= 0)
            return false;
        if (!TryDecodeBase64Url(span[..saltEnd], out byte[]? parsedSalt) || parsedSalt.Length != SaltBytes)
            return false;

        if (!TryDecodeBase64Url(span[(saltEnd + 1)..], out byte[]? parsedHash) || parsedHash.Length != length)
            return false;
        salt = parsedSalt;
        hash = parsedHash;
        return true;
    }

    static bool TryParsePhcParams(ReadOnlySpan<char> paramSpan, out int iterations, out int length)
    {
        iterations = 0;
        length = 0;
        while (!paramSpan.IsEmpty)
        {
            int comma = paramSpan.IndexOf(',');
            ReadOnlySpan<char> token = comma < 0 ? paramSpan : paramSpan[..comma];
            paramSpan = comma < 0 ? ReadOnlySpan<char>.Empty : paramSpan[(comma + 1)..];
            int eq = token.IndexOf('=');
            if (eq <= 0)
                return false;
            ReadOnlySpan<char> key = token[..eq];
            ReadOnlySpan<char> value = token[(eq + 1)..];
            if (key.SequenceEqual("i"))
            {
                if (!int.TryParse(value, out iterations))
                    return false;
            }
            else if (key.SequenceEqual("l"))
            {
                if (!int.TryParse(value, out length))
                    return false;
            }
        }

        return iterations > 0 && length > 0;
    }

    static bool TryDecodeBase64(string text, out byte[] bytes)
    {
        bytes = [];
        try
        {
            bytes = Convert.FromBase64String(text);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    static bool TryDecodeBase64Url(ReadOnlySpan<char> text, out byte[] bytes)
    {
        bytes = [];
        if (text.IsEmpty)
            return false;
        var sb = new StringBuilder(text.Length + 4);
        sb.Append(text);
        switch (text.Length % 4)
        {
            case 2: sb.Append("=="); break;
            case 3: sb.Append('='); break;
        }

        for (int i = 0; i < sb.Length; i++)
        {
            char ch = sb[i];
            if (ch == '-')
                sb[i] = '+';
            else if (ch == '_')
                sb[i] = '/';
        }

        try
        {
            bytes = Convert.FromBase64String(sb.ToString());
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }

    static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}