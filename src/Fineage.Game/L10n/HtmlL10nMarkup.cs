using System.Text.RegularExpressions;

namespace Fineage.Game.L10n;

/// <summary>
/// Extracts wire-relevant tokens from NPC and quest HTML so locale variants can be checked for parity.
/// </summary>
public static partial class HtmlL10nMarkup
{
    [GeneratedRegex(
        "action\\s*=\\s*\"([^\"]+)\"",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ActionAttribute();

    [GeneratedRegex("%[a-zA-Z0-9_]+%", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderToken();

    public static IReadOnlyList<string> BypassActions(string? html)
    {
        if (string.IsNullOrEmpty(html))
            return Array.Empty<string>();
        var list = new List<string>();
        foreach (Match match in ActionAttribute().Matches(html))
        {
            string value = match.Groups[1].Value.Trim();
            if (value.Length > 0)
                list.Add(value);
        }

        list.Sort(StringComparer.Ordinal);
        return list;
    }

    public static IReadOnlyList<string> PlaceholderTokens(string? html)
    {
        if (string.IsNullOrEmpty(html))
            return Array.Empty<string>();
        var set = new HashSet<string>(StringComparer.Ordinal);
        foreach (Match match in PlaceholderToken().Matches(html))
            set.Add(match.Value);
        var list = set.ToList();
        list.Sort(StringComparer.Ordinal);
        return list;
    }
}