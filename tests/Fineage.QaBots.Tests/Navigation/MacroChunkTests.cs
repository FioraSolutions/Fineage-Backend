using Fineage.QaBots.Navigation;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class MacroChunkTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(1023, 0)]
    [InlineData(1024, 1)]
    [InlineData(-1, -1)]
    [InlineData(-1024, -1)]
    public void ToChunk_partitions_by_1024(int world, int expectedChunk)
    {
        Assert.Equal(expectedChunk, MacroChunk.ToChunk(world));
    }

    [Fact]
    public void CenterWorld_returns_chunk_midpoint()
    {
        (int x, int y) = MacroChunk.CenterWorld(2, -1);
        Assert.Equal(MacroChunk.ChunkOrigin(2) + MacroChunk.Half, x);
        Assert.Equal(MacroChunk.ChunkOrigin(-1) + MacroChunk.Half, y);
    }
}