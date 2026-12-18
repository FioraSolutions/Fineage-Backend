using System.Security.Cryptography;
using System.Text;
using Fineage.Protocol;

namespace Fineage.Accounts;

public sealed record HandoffTicket(
    string Account,
    int CharacterId,
    string CharacterName,
    int ClassId,
    int Race,
    int Sex,
    string Token,
    long ExpiresUnixSeconds,
    string ZoneHost,
    int ZonePort)
{
    public AuthMsg ToZoneAuth() => new() { Account = Account, Password = Token };
}

/// <summary>Row returned when a zone ticket is consumed successfully (character fields from the same TX as consume).</summary>
public sealed record ConsumedZoneTicket(
    string Account,
    int CharacterId,
    string CharacterName,
    int ClassId,
    int Race,
    int Sex,
    long ExpiresUnixSeconds,
    AccountSessionFence SessionFence);

public enum ZoneTicketConsumeStatus
{
    Ok,
    Invalid,
    Expired,
    AccountBanned,
    SessionLeaseDenied,
}

public static class ZoneTickets
{
    public const int TokenByteLength = 32;
    public static readonly TimeSpan TicketTtl = TimeSpan.FromSeconds(30);

    public static string IssueToken() => Base64Url(RandomNumberGenerator.GetBytes(TokenByteLength));

    public static byte[] HashToken(string token)
    {
        if (string.IsNullOrEmpty(token))
            throw new ArgumentException("handoff token is required", nameof(token));
        byte[] bytes;
        try
        {
            bytes = Base64UrlDecode(token);
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("handoff token is not valid base64url", nameof(token), ex);
        }

        if (bytes.Length != TokenByteLength)
            throw new ArgumentException($"handoff token must decode to {TokenByteLength} bytes", nameof(token));
        return SHA256.HashData(bytes);
    }

    public static HandoffTicket BuildTicket(CharacterRecord character, string token, DateTimeOffset now) =>
        BuildTicket(character, token, now.ToUnixTimeSeconds() + (long)TicketTtl.TotalSeconds);

    public static HandoffTicket BuildTicket(CharacterRecord character, string token, long expiresUnixSeconds) =>
        new(
            character.Account,
            character.Id,
            character.Name,
            character.ClassId,
            character.Race,
            character.Sex,
            token,
            expiresUnixSeconds,
            ZoneHandoff.AdvertiseHost,
            ZoneHandoff.AdvertisePort);

    static string Base64Url(byte[] data) =>
        Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    static byte[] Base64UrlDecode(string text)
    {
        string s = text.Replace('-', '+').Replace('_', '/');
        switch (s.Length % 4)
        {
            case 2: s += "=="; break;
            case 3: s += "="; break;
        }

        return Convert.FromBase64String(s);
    }
}

public static class ZoneTicketIds
{
    public static string Require(string? zoneId)
    {
        if (string.IsNullOrWhiteSpace(zoneId))
            throw new ArgumentException("zone id is required", nameof(zoneId));
        return zoneId.Trim();
    }
}

public static class ZoneHandoff
{
    public const string Host = "127.0.0.1";
    public const int Port = 9777;

    /// <summary>Host the client should dial. <c>FINEAGE_ZONE_HOST</c>, otherwise <see cref="Host"/>.</summary>
    public static string AdvertiseHost
    {
        get
        {
            string? host = Environment.GetEnvironmentVariable("FINEAGE_ZONE_HOST");
            return string.IsNullOrWhiteSpace(host) ? Host : host.Trim();
        }
    }

    /// <summary>
    /// Zone TCP port written into the handoff ticket.
    /// <c>FINEAGE_ZONE_PORT</c> wins, then <c>FINEAGE_NET_ZONE_PORT</c>, then 9777.
    /// </summary>
    public static int AdvertisePort
    {
        get
        {
            foreach (string? text in new[]
                     {
                         Environment.GetEnvironmentVariable("FINEAGE_ZONE_PORT"),
                         Environment.GetEnvironmentVariable("FINEAGE_NET_ZONE_PORT"),
                     })
            {
                if (int.TryParse(text, out int port) && port is >= 1 and <= 65535)
                    return port;
            }

            return 9777;
        }
    }
}