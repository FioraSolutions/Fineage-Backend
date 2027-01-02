using System.Text.Json;
using System.Text.RegularExpressions;

namespace Fineage.QaBots.Director;

public static class QaDirectorAssistantJson
{
    static readonly Regex Fence = new(
        @"^\s*```(?:json)?\s*([\s\S]*?)\s*```\s*$",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public static string Normalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        string text = raw.Trim();
        Match m = Fence.Match(text);
        if (m.Success)
            text = m.Groups[1].Value.Trim();

        if (text.StartsWith('{') && text.Contains("\"kind\"", StringComparison.OrdinalIgnoreCase))
            return text;

        int start = text.IndexOf('{');
        int end = text.LastIndexOf('}');
        if (start >= 0 && end > start)
            return text[start..(end + 1)];

        return text;
    }

    public static string TruncateForLog(string text, int maxChars = 240)
    {
        if (text.Length <= maxChars)
            return text;
        return text[..maxChars] + "…";
    }

    public static bool TryExtractKind(string normalized, out string? kind)
    {
        kind = null;
        try
        {
            using var doc = JsonDocument.Parse(normalized);
            if (doc.RootElement.TryGetProperty("kind", out JsonElement k))
            {
                kind = k.GetString();
                return !string.IsNullOrWhiteSpace(kind);
            }
        }
        catch (JsonException)
        {
        }

        return false;
    }
}