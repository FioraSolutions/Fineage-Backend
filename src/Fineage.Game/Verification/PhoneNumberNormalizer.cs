using System.Text;

namespace Fineage.Game.Verification;

public static class PhoneNumberNormalizer
{
    /// <summary>
    /// Strips formatting and produces a canonical digit string with optional leading <c>+</c> for country code.
    /// Invalid input returns null (never silently substitutes a default).
    /// </summary>
    public static string? TryNormalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;

        var sb = new StringBuilder(raw.Length);
        bool seenPlus = false;
        foreach (char c in raw.Trim())
        {
            if (c == '+')
            {
                if (sb.Length > 0 || seenPlus)
                    return null;
                seenPlus = true;
                sb.Append('+');
                continue;
            }

            if (c is >= '0' and <= '9')
            {
                sb.Append(c);
                continue;
            }

            if (c is ' ' or '-' or '(' or ')')
                continue;

            return null;
        }

        int digitCount = sb.Length - (seenPlus ? 1 : 0);
        if (digitCount is < 8 or > 15)
            return null;
        return sb.ToString();
    }
}