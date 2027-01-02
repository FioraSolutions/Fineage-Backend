using Fineage.QaBots.Navigation;
using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.QaBots.Tests.Navigation;

public sealed class MacroNavigationGraphTests
{
    static GeoEngine FlatAt(int regionRx, int regionRy, int worldOriginX, int worldOriginY)
    {
        var region = GeoEngine.Region.Flat1(96);
        var geo = new GeoEngine();
        geo.SetRegion(regionRx, regionRy, region);
        return geo;
    }

    [Fact]
    public void Lazy_chunk_materializes_layer_aware_nodes()
    {
        GeoEngine geo = FlatAt(20, 18, 0, 0);
        var graph = new MacroNavigationGraph(geo);
        int wx = MacroChunk.ChunkOrigin(3) + 100;
        int wy = MacroChunk.ChunkOrigin(4) + 200;
        MacroNode node = graph.RequireNode(wx, wy, 96);
        Assert.Equal(MacroChunk.ToChunk(wx), node.Key.ChunkX);
        Assert.Equal(MacroChunk.ToChunk(wy), node.Key.ChunkY);
        Assert.Equal(0, node.Key.Layer);
    }

    [Fact]
    public void Injected_nodes_expose_declared_walk_edges()
    {
        GeoEngine geo = FlatAt(20, 18, 0, 0);
        var graph = new MacroNavigationGraph(geo);
        var left = new MacroNode(new MacroNodeKey(1, 2, 0), 1200, 2400, 96);
        var right = new MacroNode(new MacroNodeKey(2, 2, 0), 2400, 2400, 96);
        graph.InjectNodeForTests(left, [new MacroGraphEdge(right.Key, MacroEdgeKind.Walk, 1100, null)]);
        graph.InjectNodeForTests(right, []);
        IReadOnlyList<MacroGraphEdge> edges = graph.OutEdges(left.Key);
        Assert.Contains(edges, e => e.Kind == MacroEdgeKind.Walk && e.To == right.Key);
    }
}