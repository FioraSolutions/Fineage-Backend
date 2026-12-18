namespace Fineage.Game.Quests;

/// <summary>
/// Mobius Q247 (<c>Possessor of a Precious Soul - 4</c>) gate: retail Interlude grants noblesse only through Lady of the
/// Lake dialog <c>31745-05</c> (<c>set_noble</c>, tiara, <c>give_exp_sp</c>). Mobius CT0 has no village-master
/// <c>RequestNobless</c> bypass.
/// </summary>
public static class NoblesseGrant
{
    public const int GateQuestId = 247;
    public const int GateReadyCond = 2;
}