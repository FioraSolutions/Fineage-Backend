using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;

namespace Fineage.Login.Verification;

/// <summary>Ephemeral one-time link tokens for Telegram deep-link verification (hashed at rest in memory).</summary>
public sealed class AccountVerificationLinkTokens
{
    readonly byte[] _pepper;
    readonly TimeProvider _time;
    readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public AccountVerificationLinkTokens(byte[] pepper, TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(pepper);
        if (pepper.Length < 16)
            throw new ArgumentOutOfRangeException(nameof(pepper), "pepper must be at least 16 bytes");
        _pepper = pepper.ToArray();
        _time = time ?? TimeProvider.System;
    }

    public AccountVerificationLinkTokens(TimeProvider time, string webhookSecret)
        : this(Encoding.UTF8.GetBytes(webhookSecret), time)
    {
    }

    public string Issue(string account, TimeSpan ttl)
    {
        byte[] random = RandomNumberGenerator.GetBytes(24);
        string token = "verify_" + Base64Url(random);
        string hash = HashToken(token);
        var entry = new Entry(account, _time.GetUtcNow().Add(ttl));
        _entries[hash] = entry;
        return token;
    }

    public bool TryConsume(string token, out string account, out LinkTokenFailure failure)
    {
        account = "";
        failure = LinkTokenFailure.Invalid;
        if (!TryNormalizeToken(token, out string normalized))
            return false;

        string hash = HashToken(normalized);
        if (!_entries.TryGetValue(hash, out Entry? entry))
            return false;

        if (entry.Consumed)
        {
            failure = LinkTokenFailure.Reused;
            return false;
        }

        if (_time.GetUtcNow() > entry.ExpiresAtUtc)
        {
            _entries.TryRemove(hash, out _);
            failure = LinkTokenFailure.Expired;
            return false;
        }

        if (!_entries.TryUpdate(hash, entry with { Consumed = true }, entry))
        {
            failure = LinkTokenFailure.Reused;
            return false;
        }

        account = entry.Account;
        failure = LinkTokenFailure.None;
        return true;
    }

    public static bool TryNormalizeToken(string? raw, out string token)
    {
        token = "";
        if (string.IsNullOrWhiteSpace(raw))
            return false;
        token = raw.Trim();
        if (!token.StartsWith("verify_", StringComparison.Ordinal))
            return false;
        if (token.Length <= "verify_".Length)
            return false;
        return true;
    }

    string HashToken(string token)
    {
        byte[] payload = Encoding.UTF8.GetBytes(token);
        return Convert.ToHexString(HMACSHA256.HashData(_pepper, payload));
    }

    static string Base64Url(ReadOnlySpan<byte> data)
    {
        string b64 = Convert.ToBase64String(data);
        return b64.TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    sealed record Entry(string Account, DateTimeOffset ExpiresAtUtc, bool Consumed = false);

    public enum LinkTokenFailure
    {
        None,
        Invalid,
        Expired,
        Reused,
    }
}