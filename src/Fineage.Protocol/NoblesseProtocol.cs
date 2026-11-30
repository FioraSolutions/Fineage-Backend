namespace Fineage.Protocol;

/// <summary>
/// Village-master <c>RequestNobless</c> after L2J Mobius CT_0 Interlude (<c>VillageMaster</c> Q247 gate, then
/// <c>Player.setNoble</c>): the certification is only offered once the Possessor of a Precious Soul 4 gate quest is
/// ready and the character has an active subclass at level 75+. Every refusal names its own code so the player, the
/// operator log and the differential scenes all see the same reason.
/// </summary>
public static class NoblesseProtocol
{
    /// <summary>The speaker is not a village master (Mobius checks the npc type before the gate).</summary>
    public const string WrongNpc = "noblesse_wrong_npc";

    /// <summary>The character is already noble: Mobius refuses the second certification.</summary>
    public const string Already = "noblesse_already";

    /// <summary>Q247 is not started, or its condition is below the ready step.</summary>
    public const string Gate = "noblesse_gate";

    /// <summary>The character has no active subclass, or the active subclass is below level 75.</summary>
    public const string Subclass = "noblesse_subclass";

    /// <summary>The gate quest does not declare the village-master SP / adena costs.</summary>
    public const string CostsMissing = "noblesse_costs_missing";

    /// <summary>Not enough SP for the certification.</summary>
    public const string Sp = "noblesse_sp";

    /// <summary>Not enough adena for the certification.</summary>
    public const string Adena = "noblesse_adena";
}
