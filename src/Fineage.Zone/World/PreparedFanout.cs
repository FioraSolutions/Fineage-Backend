namespace Fineage.Zone.World;

/// <summary>
/// Fan-out encoded on the simulation thread; <see cref="Send"/> touches no world state and may run on the dispatcher.
/// </summary>
internal readonly record struct PreparedFanout(Action Send, IReadOnlyList<int> AudienceIds);