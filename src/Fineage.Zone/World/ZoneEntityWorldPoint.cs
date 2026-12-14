using Fineage.Protocol;

namespace Fineage.Zone.World;

static class ZoneEntityWorldPoint
{
    /// <summary>The entity's position now, as the point a message carries (the one conversion of an entity to a <see cref="WorldPoint"/>).</summary>
    internal static WorldPoint ToWorldPoint(this ZoneEntity entity) => new(entity.X, entity.Y, entity.Z);
}
