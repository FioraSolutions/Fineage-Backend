namespace Fineage.QaBots.Navigation;

public readonly record struct MacroNodeKey(int ChunkX, int ChunkY, int Layer)
{
    public static MacroNodeKey FromWorld(int worldX, int worldY, int layer) =>
        new(MacroChunk.ToChunk(worldX), MacroChunk.ToChunk(worldY), layer);

    public (int X, int Y) ChunkCenterWorld => MacroChunk.CenterWorld(ChunkX, ChunkY);
}