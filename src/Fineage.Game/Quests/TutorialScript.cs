using System.Globalization;

namespace Fineage.Game.Quests;

/// <summary>
/// Ids and event parsing of the Mobius CT0 newbie tutorial scripts. Their steps are data
/// (<c>data/quests/00255_tutorial</c>, <c>00999_t0_tutorial</c>, <c>00256_newbie_helper</c>); this class only
/// names the rows the zone triggers and reads the event strings the way <c>Q00255_Tutorial.onEvent</c> does.
/// </summary>
public static class TutorialScript
{
    /// <summary>Mobius <c>Q00255_Tutorial</c> (<c>super(-1, "Tutorial")</c>): the hidden tutorial event machine.</summary>
    public const int QuestId = 255;

    /// <summary>Mobius <c>Q00999_T0Tutorial</c> (a <c>Script</c>): Newbie Helper / Gremlin / Grand Master.</summary>
    public const int T0QuestId = 999;

    /// <summary>
    /// Mobius <c>ai.others.NewbieHelper</c> (a <c>Script</c>): the Newbie Guide one-time gift state. Interlude has no quest
    /// 256; the id only keys the hidden row (characters that got the gift before #1203 already carry it).
    /// </summary>
    public const int NewbieGuideQuestId = 256;

    /// <summary>Mobius <c>QuestState</c> var the tutorial chain hinges on (Q255 <c>Ex</c>).</summary>
    public const string ExVar = "Ex";

    /// <summary>Mobius <c>EnterWorld.loadTutorial</c> → <c>notifyEvent("UC")</c>.</summary>
    public const string EnterWorld = "UC";

    /// <summary>Mobius <c>PlayerStatus.doDie</c> → <c>CE30</c>.</summary>
    public const string Died = "CE30";

    /// <summary>Mobius <c>PlayerStat.addLevel</c> → <c>CE40</c>.</summary>
    public const string LevelUp = "CE40";

    /// <summary>Mobius <c>PlayerStatus.setCurrentHp</c> at HP ≤ 30% → <c>CE45</c>.</summary>
    public const string LowHp = "CE45";

    /// <summary>Mobius <c>Item.pickupMe</c> → <c>"CE" + itemId</c>.</summary>
    public static string PickedUp(int itemId) => "CE" + itemId.ToString(CultureInfo.InvariantCulture);

    /// <summary>Mobius <c>RequestTutorialQuestionMark</c> → <c>"QM" + number</c>.</summary>
    public static string QuestionMark(int number) => "QM" + number.ToString(CultureInfo.InvariantCulture);

    /// <summary>Mobius <c>RequestTutorialClientEvent</c> → <c>"CE" + eventId</c>.</summary>
    public static string ClientEvent(int eventId) => "CE" + eventId.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// The datapack event a raw Q255 event string selects, read like <c>Q00255_Tutorial.onEvent</c>: <c>UC*</c> and
    /// <c>QT*</c> are their prefix; <c>TE</c> / <c>CE</c> / <c>QM</c> are the prefix plus
    /// <c>Integer.parseInt(event.substring(2))</c>, so the page link <c>TE02</c> is event <c>TE2</c>. Null when no branch of
    /// the script handles the string (plain <c>TE</c>, any other text) or when the number does not parse, which Mobius
    /// turns into a NumberFormatException; <paramref name="error"/> then says why.
    /// </summary>
    public static string? Event(string raw, out string? error)
    {
        error = null;
        if (raw.StartsWith("UC", StringComparison.Ordinal))
            return EnterWorld;
        if (raw.StartsWith("QT", StringComparison.Ordinal))
            return "QT";
        if (!(raw.StartsWith("TE", StringComparison.Ordinal) || raw.StartsWith("CE", StringComparison.Ordinal) ||
              raw.StartsWith("QM", StringComparison.Ordinal)))
            return null;
        string prefix = raw[..2];
        string rest = raw[2..];
        if (prefix == "TE" && rest.Length == 0)
            return null;
        if (!int.TryParse(rest, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number))
        {
            error = $"tutorial event '{raw}' has no integer after {prefix}";
            return null;
        }

        return prefix + number.ToString(CultureInfo.InvariantCulture);
    }
}
