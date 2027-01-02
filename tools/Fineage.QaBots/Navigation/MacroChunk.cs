namespace Fineage.QaBots.Navigation;

/// <summary>1024-world-unit macro partition used for world-scale QA routing.</summary>
public static class MacroChunk
{
    public const int Size = 1024;
    public const int Half = Size / 2;

    public static int ToChunk(int worldCoord) =>
        worldCoord >= 0 ? worldCoord / Size : (worldCoord - Size + 1) / Size;

    public static int ChunkOrigin(int chunkIndex) => chunkIndex * Size;

    public static (int X, int Y) CenterWorld(int chunkX, int chunkY) =>
        (ChunkOrigin(chunkX) + Half, ChunkOrigin(chunkY) + Half);

    public static long Key(int chunkX, int chunkY) => ((long)chunkX << 32) | (uint)chunkY;
}