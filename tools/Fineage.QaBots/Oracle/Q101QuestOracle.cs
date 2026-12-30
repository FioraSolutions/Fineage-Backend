namespace Fineage.QaBots.Oracle;

/// <summary>
/// Mobius CT0 Interlude Q101 rewards and ids (see <c>scripts/gen_race_starters_101_104_106.py</c> and
/// <c>tests/Fineage.Game.Tests/RaceStarterQuestTests</c>). Pinned <c>ref/acis-382-stable</c> has no quest datapack;
/// npc combat stats for mobs 20361/20362 are cross-checked there when needed.
/// </summary>
public static class Q101QuestOracle
{
    public const int QuestId = 101;
    public const int RoienTemplateId = 30008;
    public const int AltranTemplateId = 30283;
    public const int TunathMarksmanTemplateId = 20361;
    public const int TunathWarriorTemplateId = 20362;

    public const int LetterItemId = 796;
    public const int DirectionsItemId = 937;
    public const int BladeTopItemId = 741;
    public const int BladeBottomItemId = 740;
    public const int AltranNoteItemId = 742;
    public const int SwordHandleItemId = 739;
    public const int SwordRewardItemId = 738;

    public const int CompletionExp = 25747;
    public const int CompletionAdena = 10981;
}