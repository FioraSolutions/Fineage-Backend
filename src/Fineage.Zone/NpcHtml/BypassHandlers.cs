namespace Fineage.Zone.NpcHtml;

/// <summary>Mobius <c>ChatLink</c>. Page 0 runs first talk again. Any other page is that chat file.</summary>
public sealed class ChatBypassHandler : IBypassHandler
{
    readonly LocalizedHtml _pages;

    public ChatBypassHandler(LocalizedHtml pages)
    {
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
    }

    public IReadOnlyList<string> Commands { get; } = ["Chat"];

    public BypassReply Handle(BypassCall call)
    {
        int page = NpcHtmlPaths.ChatPage(call.Command);
        if (page == 0)
            return BypassReply.TalkAgain();
        return BypassReply.Page(_pages.ReadNpc(call.Language, call.NpcType, call.NpcId, page));
    }
}

/// <summary>Mobius <c>Link</c>. The path stays under <c>data/html</c>.</summary>
public sealed class LinkBypassHandler : IBypassHandler
{
    readonly LocalizedHtml _pages;

    public LinkBypassHandler(LocalizedHtml pages)
    {
        _pages = pages ?? throw new ArgumentNullException(nameof(pages));
    }

    public IReadOnlyList<string> Commands { get; } = ["Link"];

    public BypassReply Handle(BypassCall call)
    {
        if (call.Command.Contains("fishing_championship.htm", StringComparison.OrdinalIgnoreCase))
            return BypassReply.ServiceCall(Fineage.Protocol.NpcServiceIntent.FishingChampionshipClaim);
        var page = _pages.ReadLink(call.Language, call.NpcType, call.Command);
        if (page.RejectedPath)
            return BypassReply.Fail("bad_request");
        return BypassReply.Page(page.Html);
    }
}

/// <summary>
/// Mobius <c>Quest</c> bypass. No script name opens the quest list.
/// <c>Quest &lt;id&gt;</c> is the talk hook. <c>Quest &lt;id&gt; &lt;event&gt;</c> is the adv-event hook.
/// <c>quest_talk:</c> and <c>quest_event:</c> are the links already used by quest HTML.
/// A non-numeric script name is a readable page, because those Mobius quest classes are not loaded.
/// </summary>
public sealed class QuestBypassHandler : IBypassHandler
{
    public const string Unavailable = "<html><body>%npcname%:<br>That action is not implemented yet.</body></html>";

    /// <summary>
    /// <c>Quest</c> is the Mobius quest bypass. <c>Script</c> with no name is the Quest button
    /// in the Interlude HTML (<c>bypass Script</c>). <c>questlist</c> is the adventurer guild list.
    /// </summary>
    public IReadOnlyList<string> Commands { get; } = ["Quest", "Script", "questlist"];

    public BypassReply Handle(BypassCall call)
    {
        var command = call.Command.Trim();
        if (command.StartsWith("quest_talk:", StringComparison.OrdinalIgnoreCase))
        {
            if (!int.TryParse(command["quest_talk:".Length..], out int talkId) || talkId <= 0)
                return BypassReply.Page(Unavailable);
            return BypassReply.Quest(talkId, "");
        }

        if (command.StartsWith("quest_event:", StringComparison.OrdinalIgnoreCase))
        {
            var rest = command["quest_event:".Length..];
            var parts = rest.Split(':', 2);
            if (parts.Length == 2 && int.TryParse(parts[0], out int eventId) && eventId > 0)
            {
                string evt = QuestBypassEvents.NormalizeEvent(parts[1]);
                if (evt.Length > 0)
                    return BypassReply.Quest(eventId, evt);
            }
            return BypassReply.Page(Unavailable);
        }

        var token = BypassCommands.Token(command);
        if (token.Equals("questlist", StringComparison.OrdinalIgnoreCase))
            return BypassReply.QuestList();

        var args = command.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (args.Length <= 1)
            return BypassReply.QuestList();
        if (!int.TryParse(args[1], out int questId) || questId <= 0)
        {
            if (QuestBypassEvents.TryParseMobiusQuestClass(args[1], out int mobiusQuestId))
            {
                if (args.Length == 2)
                    return BypassReply.Quest(mobiusQuestId, "");
                string mobiusEvent = QuestBypassEvents.NormalizeEvent(string.Join(' ', args.Skip(2)));
                if (mobiusEvent.Length == 0)
                    return BypassReply.Page(Unavailable);
                return BypassReply.Quest(mobiusQuestId, mobiusEvent);
            }

            // Named Mobius script (SymbolMaker, village_master, …). Keep the full event tail so
            // "Wear 4453" / "Cancel 1" survive — args[2] alone dropped the dye id.
            if (args[1].Length <= 64 && args[1].All(c => char.IsAsciiLetterOrDigit(c) || c == '_'))
            {
                string scriptEvent = args.Length > 2
                    ? string.Join(' ', args.Skip(2))
                    : "";
                return BypassReply.Script(args[1], scriptEvent);
            }
            return BypassReply.Page(Unavailable);
        }
        if (args.Length == 2)
            return BypassReply.Quest(questId, "");
        return BypassReply.Quest(questId, QuestBypassEvents.NormalizeEvent(string.Join(' ', args.Skip(2))));
    }
}

/// <summary>
/// Readable stand-in for a service that does not run yet.
/// The sentence is <c>{Service} is not implemented yet.</c>
/// </summary>
public sealed class StubBypassHandler : IBypassHandler
{
    public StubBypassHandler(string service, params string[] commands)
    {
        if (string.IsNullOrWhiteSpace(service))
            throw new ArgumentException("Service name is empty.", nameof(service));
        if (commands == null || commands.Length == 0)
            throw new ArgumentException("A stub needs at least one command.", nameof(commands));
        Service = service.Trim();
        Commands = commands;
    }

    public string Service { get; }

    public IReadOnlyList<string> Commands { get; }

    public BypassReply Handle(BypassCall call) =>
        BypassReply.Page($"<html><body>%npcname%:<br>{Service} is not implemented yet.</body></html>");
}
