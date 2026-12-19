using System.Security.Cryptography.X509Certificates;

namespace Fineage.Net.Host;

/// <summary>Required set of acceptable server SPKI SHA-256 pins (primary + backup).</summary>
public sealed class NetTlsSpkiPins
{
    readonly HashSet<string> _pins;

    NetTlsSpkiPins(IEnumerable<string> pins)
    {
        _pins = new HashSet<string>(pins, StringComparer.Ordinal);
    }

    public bool Matches(X509Certificate2 leaf) =>
        _pins.Contains(NetTlsSpki.ComputeSha256Pin(leaf));

    public static NetTlsSpkiPins LoadFromConfigured()
    {
        string? text = Environment.GetEnvironmentVariable(NetTcpTlsSettings.SpiPinsVariable);
        if (string.IsNullOrWhiteSpace(text))
        {
            throw new InvalidOperationException(
                $"{NetTcpTlsSettings.SpiPinsVariable} is not set; Net TCP TLS clients require at least one SPKI SHA-256 pin.");
        }

        return Parse(text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
    }

    public static NetTlsSpkiPins Parse(IEnumerable<string> pins)
    {
        var list = new List<string>();
        foreach (string part in pins)
        {
            if (string.IsNullOrWhiteSpace(part))
                continue;
            string pin = part.Trim();
            if (pin.Length < 40 || pin.Any(c => c is not (>= 'A' and <= 'Z' or >= 'a' and <= 'z' or >= '0' and <= '9' or '+' or '/' or '=')))
            {
                throw new InvalidOperationException(
                    $"Invalid SPKI pin '{pin}' (expected Base64 SHA-256 of SubjectPublicKeyInfo).");
            }

            list.Add(pin);
        }

        if (list.Count == 0)
            throw new InvalidOperationException("At least one SPKI pin is required.");

        return new NetTlsSpkiPins(list);
    }
}