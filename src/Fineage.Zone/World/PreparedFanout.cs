namespace Fineage.Zone.World;

/// <summary>
/// Fan-out encoded on the simulation thread; <see cref="Send"/> touches no world state and may run on the dispatcher.
/// Reference type so <see cref="System.Reflection.DispatchProxy"/> test doubles can return null without unboxing faults.
/// </summary>
internal sealed record PreparedFanout(Action Send, IReadOnlyList<int> AudienceIds)
{
    public static readonly PreparedFanout Empty = new(static () => { }, []);
}