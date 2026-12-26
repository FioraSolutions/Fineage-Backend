namespace Fineage.Protocol;

/// <summary>Mobius CT0 Interlude <c>RequestActionUse</c> pet / servitor basic orders (PR A of #1473).</summary>
public enum SummonActionOwner
{
    PetOrServitor,
    ServitorOnly,
}

public enum SummonActionKind
{
    ToggleFollow,
    Attack,
    Stop,
    PickUp,
    UnsummonPet,
    UnsummonServitor,
    MoveTo,
    SinEaterChat,
}

public readonly record struct SummonActionEntry(SummonActionOwner Owner, SummonActionKind Kind);

/// <summary>Pure routing table for summon <c>RequestActionUse</c> ids handled in zone PR A.</summary>
public static class SummonActionTable
{
    static readonly Dictionary<int, SummonActionEntry> Map = new()
    {
        [15] = new(SummonActionOwner.PetOrServitor, SummonActionKind.ToggleFollow),
        [16] = new(SummonActionOwner.PetOrServitor, SummonActionKind.Attack),
        [17] = new(SummonActionOwner.PetOrServitor, SummonActionKind.Stop),
        [18] = new(SummonActionOwner.PetOrServitor, SummonActionKind.PickUp),
        [19] = new(SummonActionOwner.PetOrServitor, SummonActionKind.UnsummonPet),
        [21] = new(SummonActionOwner.ServitorOnly, SummonActionKind.ToggleFollow),
        [22] = new(SummonActionOwner.ServitorOnly, SummonActionKind.Attack),
        [23] = new(SummonActionOwner.ServitorOnly, SummonActionKind.Stop),
        [52] = new(SummonActionOwner.ServitorOnly, SummonActionKind.UnsummonServitor),
        [53] = new(SummonActionOwner.ServitorOnly, SummonActionKind.MoveTo),
        [54] = new(SummonActionOwner.PetOrServitor, SummonActionKind.MoveTo),
        [1001] = new(SummonActionOwner.PetOrServitor, SummonActionKind.SinEaterChat),
    };

    public static bool TryGet(int actionId, out SummonActionEntry entry) => Map.TryGetValue(actionId, out entry);

    /// <summary>Mobius passive summons cannot receive an attack order.</summary>
    public static bool IsPassiveSummonNpc(int npcId) =>
        npcId is 12564 or 12621 or (>= 14702 and <= 14736);
}