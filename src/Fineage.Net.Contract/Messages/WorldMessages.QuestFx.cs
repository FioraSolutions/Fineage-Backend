namespace Fineage.Net.Contract
{
    public sealed class QuestDirectionNetMsg
    {
        public int QuestId { get; set; }
        public bool Show { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
        public int Z { get; set; }
    }

    /// <summary>Mobius <c>ExSetCompassZoneCode</c> value: ALTERED 8, SIEGEWARZONE2 11, PEACE 12, SSQ 13, PVP 14, GENERAL 15.</summary>
    public sealed class CompassZoneNetMsg
    {
        public int ZoneCode { get; set; }
    }

    /// <summary>Mobius <c>ExShowQuestMark</c>: the quest whose step just changed.</summary>
    public sealed class ShowQuestMarkNetMsg
    {
        public int QuestId { get; set; }
    }

    public enum TutorialUiKind : byte
    {
        ShowHtml = 1,
        CloseHtml = 2,
        QuestionMark = 3,
        EnableClientEvent = 4,
    }

    public sealed class TutorialUiNetMsg
    {
        public TutorialUiKind Kind { get; set; }
        public string Html { get; set; } = "";
        public int EventId { get; set; }
        public bool On { get; set; }
    }

    /// <summary>Mobius <c>RequestTutorialLinkHtml</c> / <c>RequestTutorialPassCmdToServer</c>: the link or command text.</summary>
    public sealed class RequestTutorialTextNetMsg
    {
        public string Text { get; set; } = "";
    }

    /// <summary>Mobius <c>RequestTutorialQuestionMark</c> (question number) / <c>RequestTutorialClientEvent</c> (event id).</summary>
    public sealed class RequestTutorialNumberNetMsg
    {
        public int Number { get; set; }
    }
}
