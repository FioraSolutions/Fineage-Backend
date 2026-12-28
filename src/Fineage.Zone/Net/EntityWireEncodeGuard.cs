using Fineage.Zone.World;

namespace Fineage.Zone.Net;

/// <summary>
/// Shared wire gate: generation 0 means BeginLife was skipped — log and drop, never encode.
/// </summary>
static class EntityWireEncodeGuard
{
    public static bool ShouldDrop(uint generation, string messageKind, int objectId)
    {
        if (generation != 0)
            return false;
        ZoneLog.Error($"wire encode dropped {messageKind} for objectId={objectId}: generation=0 (BeginLife missing)");
        return true;
    }
}