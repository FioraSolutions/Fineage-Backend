using System.Text.RegularExpressions;

namespace Fineage.Zone.NpcHtml;

/// <summary>
/// Mobius quest adv-event tokens are file stems (<c>30957-3</c>, <c>accept</c>). Generated quest HTML still
/// carries the page suffix (<c>quest_event:362:30957-02.htm</c>) and the Interlude client may send
/// <c>Script Q00362_BardsMandolin 30957-3.htm</c>. One normalization path feeds HTML-action cache,
/// validation, and the quest engine.
/// </summary>
public static partial class QuestBypassEvents
{
    [GeneratedRegex(@"^Q0*(\d+)_", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex MobiusQuestClassRegex();

    /// <summary>Strip a trailing <c>.htm</c> / <c>.html</c> Mobius page suffix from an event token.</summary>
    public static string NormalizeEvent(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";
        string s = raw.Trim();
        if (s.EndsWith(".htm", StringComparison.OrdinalIgnoreCase))
            return s[..^4];
        if (s.EndsWith(".html", StringComparison.OrdinalIgnoreCase))
            return s[..^5];
        return s;
    }

    /// <summary>Mobius quest class folder name (<c>Q00362_BardsMandolin</c>) → journal quest id <c>362</c>.</summary>
    public static bool TryParseMobiusQuestClass(string? name, out int questId)
    {
        questId = 0;
        if (string.IsNullOrWhiteSpace(name))
            return false;
        var m = MobiusQuestClassRegex().Match(name.Trim());
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out questId) || questId <= 0)
            return false;
        return true;
    }

    /// <summary>
    /// Fold <c>Quest|Script Q00… &lt;event&gt;</c> into the <c>quest_talk:</c> / <c>quest_event:</c> wire the
    /// datapack HTML caches. Returns false for numeric <c>Quest 362 …</c> (handled directly by the handler).
    /// </summary>
    public static bool TryMobiusClassWireToQuestEvent(string command, out string questEventWire)
    {
        questEventWire = "";
        if (string.IsNullOrWhiteSpace(command))
            return false;

        var args = command.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (args.Length < 2)
            return false;
        if (!args[0].Equals("Script", StringComparison.OrdinalIgnoreCase) &&
            !args[0].Equals("Quest", StringComparison.OrdinalIgnoreCase))
            return false;
        if (int.TryParse(args[1], out _))
            return false;
        if (!TryParseMobiusQuestClass(args[1], out int questId))
            return false;

        if (args.Length == 2)
        {
            questEventWire = $"quest_talk:{questId}";
            return true;
        }

        string evt = NormalizeEvent(string.Join(' ', args.Skip(2)));
        if (evt.Length == 0)
            return false;
        questEventWire = $"quest_event:{questId}:{evt}";
        return true;
    }

    /// <summary>Canonical <c>quest_event:&lt;id&gt;:&lt;event&gt;</c> with a normalized event suffix.</summary>
    public static string NormalizeQuestEventWire(string wire)
    {
        if (!wire.StartsWith("quest_event:", StringComparison.OrdinalIgnoreCase))
            return wire;
        var rest = wire["quest_event:".Length..];
        int colon = rest.IndexOf(':');
        if (colon <= 0)
            return wire;
        if (!int.TryParse(rest[..colon], out int questId) || questId <= 0)
            return wire;
        string evt = NormalizeEvent(rest[(colon + 1)..]);
        return evt.Length == 0 ? wire : $"quest_event:{questId}:{evt}";
    }
}