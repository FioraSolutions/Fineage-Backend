namespace Fineage.Zone.World;

/// <summary>
/// Authoritative zone-scoped wire generations keyed by object id. Only <see cref="BeginLife"/> creates or advances;
/// encoders read via <see cref="TryGetGeneration"/> and must never fabricate generation 1 silently.
/// </summary>
public interface IEntityWireGeneration
{
    /// <summary>
    /// Start a new client-visible life for <paramref name="objectId"/>: first sight returns 1, later calls return the
    /// next value (wrap-safe, never 0).
    /// </summary>
    uint BeginLife(int objectId);

    bool TryGetGeneration(int objectId, out uint generation);
}