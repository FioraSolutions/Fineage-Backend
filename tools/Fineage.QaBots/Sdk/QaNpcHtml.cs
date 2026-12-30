using System.Text.RegularExpressions;

namespace Fineage.QaBots.Sdk;

/// <summary>One clickable bypass link from server HTML (no client-side quest routing).</summary>
public readonly record struct QaHtmlLink(string Label, string BypassCommand);

/// <summary>Parses Mobius-style <c>&lt;a action="bypass …"&gt;</c> links from pages the zone sends.</summary>
public static partial class QaNpcHtml
{
    [GeneratedRegex(
        "<a\\s[^>]*action=\"bypass(?:\\s+-h)?\\s+npc_(?:%objectId%|\\d+)_(?<cmd>[^\"]+)\"[^>]*>(?<label>.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AnchorNpcBypass();

    [GeneratedRegex(
        "<a\\s[^>]*action=\"(?<cmd>(?:bypass(?:\\s+-h)?\\s+)?(?:Script|Quest|quest_event|quest_talk):[^\"]*)\"[^>]*>(?<label>.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AnchorScriptBypass();

    [GeneratedRegex(
        "<a\\s[^>]*action=\"(?<cmd>(?:bypass(?:\\s+-h)?\\s+)?(?:Script|Quest)\\s+[^\"]+)\"[^>]*>(?<label>.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AnchorScriptMobiusBypass();

    [GeneratedRegex(
        "<a\\s[^>]*action=\"bypass(?:\\s+-h)?\\s+(?<cmd>Script)\"[^>]*>(?<label>.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline)]
    private static partial Regex AnchorQuestListBypass();

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex StripTags();

    public static IReadOnlyList<QaHtmlLink> Links(string html)
    {
        if (string.IsNullOrWhiteSpace(html))
            return [];

        var links = new List<QaHtmlLink>();
        void AddMatches(Regex regex)
        {
            foreach (Match m in regex.Matches(html))
            {
                string cmd = NormalizeBypassCommand(m.Groups["cmd"].Value);
                if (cmd.Length == 0)
                    continue;
                string label = StripTags().Replace(m.Groups["label"].Value, "").Trim();
                links.Add(new QaHtmlLink(label, cmd));
            }
        }

        AddMatches(AnchorScriptBypass());
        AddMatches(AnchorScriptMobiusBypass());
        AddMatches(AnchorQuestListBypass());
        AddMatches(AnchorNpcBypass());
        return links;
    }

    internal static string NormalizeBypassCommand(string raw)
    {
        string cmd = raw.Trim();
        if (cmd.StartsWith("bypass", StringComparison.OrdinalIgnoreCase))
        {
            cmd = cmd["bypass".Length..].TrimStart();
            if (cmd.StartsWith("-h", StringComparison.OrdinalIgnoreCase))
                cmd = cmd[2..].TrimStart();
        }

        return cmd.Trim();
    }
}