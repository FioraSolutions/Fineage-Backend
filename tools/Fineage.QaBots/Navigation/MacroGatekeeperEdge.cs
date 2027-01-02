namespace Fineage.QaBots.Navigation;

/// <summary>Teleport macro edge backed by live datapack rows (spawn + teleports.json).</summary>
public sealed class MacroGatekeeperEdge
{
    public MacroGatekeeperEdge(
        MacroNodeKey from,
        MacroNodeKey to,
        int gatekeeperNpcId,
        string teleportList,
        int destinationId,
        int spawnX,
        int spawnY,
        int spawnZ,
        int destX,
        int destY,
        int destZ,
        int quotedAdenaFee,
        bool requiresNoblesse)
    {
        From = from;
        To = to;
        GatekeeperNpcId = gatekeeperNpcId;
        TeleportList = teleportList;
        DestinationId = destinationId;
        SpawnX = spawnX;
        SpawnY = spawnY;
        SpawnZ = spawnZ;
        DestX = destX;
        DestY = destY;
        DestZ = destZ;
        QuotedAdenaFee = quotedAdenaFee;
        RequiresNoblesse = requiresNoblesse;
    }

    public MacroNodeKey From { get; }
    public MacroNodeKey To { get; }
    public int GatekeeperNpcId { get; }
    public string TeleportList { get; }
    public int DestinationId { get; }
    public int SpawnX { get; }
    public int SpawnY { get; }
    public int SpawnZ { get; }
    public int DestX { get; }
    public int DestY { get; }
    public int DestZ { get; }
    public int QuotedAdenaFee { get; }
    public bool RequiresNoblesse { get; }
}