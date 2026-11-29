namespace Fineage.Protocol;

/// <summary>
/// Trainer skill acquisition refusals. Mobius <c>RequestAcquireSkill</c> answers a blocked row with one of three
/// SystemMessages (276 prerequisite/item, 278 SP, and the level line) and re-sends the list; the code below is what
/// the zone handler returns to the ingress for the same refusal, so a client rejection and the log carry one name.
/// </summary>
public static class TrainerProtocol
{
    /// <summary>Mobius <c>checkPlayerSkill</c>: the character is below the row's level.</summary>
    public const string Level = "learn_level";

    /// <summary>Mobius <c>checkPlayerSkill</c>: not enough SP for the row.</summary>
    public const string Sp = "learn_sp";

    /// <summary>Mobius <c>checkPlayerSkill</c>: a prerequisite skill or an item the row costs is missing.</summary>
    public const string Materials = "learn_materials";

    /// <summary>Mobius <c>RequestAcquireSkill</c>: the requested id is not a row the trainer offers.</summary>
    public const string Unknown = "learn_unknown";
}
