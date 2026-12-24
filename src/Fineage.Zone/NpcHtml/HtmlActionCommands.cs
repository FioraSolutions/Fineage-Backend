namespace Fineage.Zone.NpcHtml;

/// <summary>
/// One canonical bypass string for HTML-action cache and validation. Matches Fineage Unity
/// <c>NetBypass.Normalize</c> (NetNpcSession.cs) and Mobius <c>RequestBypassToServer</c> after the
/// client strips <c>bypass -h</c> / <c>npc_&lt;id&gt;_</c>: the verb (e.g. <c>Chat 1</c>) with
/// <see cref="Fineage.Protocol.BypassRequestMsg.NpcObjectId"/> on the packet.
/// </summary>
public static class HtmlActionCommands
{
    public static string Canonicalize(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "";

        string s = raw.Trim();
        bool trimmed = true;
        while (trimmed && s.Length > 0)
        {
            trimmed = false;
            if (Starts(s, "bypass -h "))
            {
                s = s["bypass -h ".Length..].Trim();
                trimmed = true;
            }
            else if (Starts(s, "bypass "))
            {
                s = s["bypass ".Length..].Trim();
                trimmed = true;
            }
            else if (Starts(s, "-h "))
            {
                s = s[3..].Trim();
                trimmed = true;
            }
        }

        if (Starts(s, "npc_"))
        {
            int second = s.IndexOf('_', 4);
            if (second > 4 && int.TryParse(s.AsSpan(4, second - 4), out int id) && id > 0)
                s = s[(second + 1)..].Trim();
        }

        if (QuestBypassEvents.TryMobiusClassWireToQuestEvent(s, out string mobiusQuest))
            s = mobiusQuest;
        else if (s.StartsWith("quest_event:", StringComparison.OrdinalIgnoreCase))
            s = QuestBypassEvents.NormalizeQuestEventWire(s);

        return s;
    }

    static bool Starts(string text, string prefix) =>
        text.Length >= prefix.Length &&
        text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
}