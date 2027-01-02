using Fineage.Game.Services;
using Fineage.LoadTest.Travel;
using Fineage.Zone.Geo;

namespace Fineage.QaBots.Navigation;

/// <summary>
/// Lazy macro navigation graph: 1024-unit walkable chunks (layer-aware) plus gatekeeper teleports from datapack.
/// </summary>
public sealed class MacroNavigationGraph
{
    public const int LayerSampleStep = 256;
    public const int BorderSampleStep = 128;
    public const float TeleportOverheadWalkUnits = 900f;
    public const float AdenaEquivalentWalkUnits = 0.35f;

    readonly GeoEngine _geo;
    readonly object _gate = new();
    readonly Dictionary<MacroNodeKey, MacroNode> _nodes = new();
    readonly Dictionary<MacroNodeKey, List<MacroGraphEdge>> _outEdges = new();
    readonly List<MacroGatekeeperEdge> _gatekeeperEdges;
    bool _gatekeepersLinked;

    public MacroNavigationGraph(GeoEngine geo, IEnumerable<MacroGatekeeperEdge>? gatekeeperEdges = null)
    {
        ArgumentNullException.ThrowIfNull(geo);
        _geo = geo;
        _gatekeeperEdges = gatekeeperEdges?.ToList() ?? [];
    }

    public static MacroNavigationGraph LoadDefault(GeoEngine geo, string? dataDir = null)
    {
        string resolved = GatekeeperDirectory.ResolveDataDir(dataDir);
        var catalog = TeleportCatalog.Load(resolved);
        var directory = GatekeeperDirectory.Load(resolved);
        var edges = MacroGatekeeperEdgeIndex.Build(catalog, directory, DateTimeOffset.UtcNow, layerGeo: geo);
        return new MacroNavigationGraph(geo, edges);
    }

    public IReadOnlyList<MacroGatekeeperEdge> GatekeeperEdges => _gatekeeperEdges;

    public bool TryGetNode(MacroNodeKey key, out MacroNode node)
    {
        lock (_gate)
        {
            if (_nodes.TryGetValue(key, out node!))
                return true;
        }

        if (!TryMaterializeChunk(key.ChunkX, key.ChunkY, out _))
            return false;

        lock (_gate)
            return _nodes.TryGetValue(key, out node!);
    }

    public MacroNode RequireNode(int worldX, int worldY, int worldZ)
    {
        int layer = _geo.HasGeo(worldX, worldY) ? _geo.ResolveLayerIndex(worldX, worldY, worldZ) : 0;
        var key = MacroNodeKey.FromWorld(worldX, worldY, layer);
        if (TryGetNode(key, out MacroNode? node))
            return node;
        throw new InvalidOperationException($"macro node missing for world {worldX},{worldY},{worldZ} layer {layer}");
    }

    public IReadOnlyList<MacroGraphEdge> OutEdges(MacroNodeKey from)
    {
        EnsureWalkNeighborhood(from);
        lock (_gate)
            return _outEdges.TryGetValue(from, out var list) ? list : [];
    }

    void EnsureWalkNeighborhood(MacroNodeKey center)
    {
        for (int dx = -1; dx <= 1; dx++)
            for (int dy = -1; dy <= 1; dy++)
                TryMaterializeChunk(center.ChunkX + dx, center.ChunkY + dy, out _);
        EnsureGatekeeperLinks();
    }

    bool TryMaterializeChunk(int chunkX, int chunkY, out IReadOnlyList<MacroNodeKey> keys)
    {
        keys = [];
        var discovered = new List<MacroNodeKey>();
        var layerBits = new HashSet<int>();
        int ox = MacroChunk.ChunkOrigin(chunkX);
        int oy = MacroChunk.ChunkOrigin(chunkY);
        for (int lx = 0; lx < MacroChunk.Size; lx += LayerSampleStep)
        {
            for (int ly = 0; ly < MacroChunk.Size; ly += LayerSampleStep)
            {
                int wx = ox + lx;
                int wy = oy + ly;
                if (!_geo.HasGeo(wx, wy))
                    continue;
                int layers = _geo.LayerCountAt(wx, wy);
                for (int layer = 0; layer < layers; layer++)
                    layerBits.Add(layer);
            }
        }

        if (layerBits.Count == 0)
            return false;

        lock (_gate)
        {
            foreach (int layer in layerBits)
            {
                var key = new MacroNodeKey(chunkX, chunkY, layer);
                if (_nodes.ContainsKey(key))
                {
                    discovered.Add(key);
                    continue;
                }

                (int cx, int cy) = MacroChunk.CenterWorld(chunkX, chunkY);
                if (!_geo.TryGetLayerAt(cx, cy, layer, out var cell))
                    continue;
                int cz = cell.WorldZ;
                _nodes[key] = new MacroNode(key, cx, cy, cz);
                _outEdges[key] = [];
                discovered.Add(key);
            }
        }

        LinkWalkEdgesInChunkNeighborhood(chunkX, chunkY);
        keys = discovered;
        return discovered.Count > 0;
    }

    void LinkWalkEdgesInChunkNeighborhood(int chunkX, int chunkY)
    {
        lock (_gate)
        {
            for (int dx = -1; dx <= 1; dx++)
                for (int dy = -1; dy <= 1; dy++)
                {
                    int cx = chunkX + dx;
                    int cy = chunkY + dy;
                    foreach (var source in _nodes.Values.Where(n => n.Key.ChunkX == cx && n.Key.ChunkY == cy))
                        EnsureWalkEdgesFrom(source.Key);
                }
        }
    }

    void EnsureWalkEdgesFrom(MacroNodeKey from)
    {
        if (!_nodes.TryGetValue(from, out MacroNode? source))
            return;

        foreach (var (ndx, ndy) in CardinalAndDiagonalChunkOffsets)
        {
            int ncx = from.ChunkX + ndx;
            int ncy = from.ChunkY + ndy;
            foreach (var target in _nodes.Values.Where(n => n.Key.ChunkX == ncx && n.Key.ChunkY == ncy))
            {
                if (target.Key == from)
                    continue;
                if (!TryChunkWalkLink(source, target))
                    continue;
                AddWalkEdge(from, target.Key, source.Distance2dTo(target));
            }
        }
    }

    static readonly (int Dx, int Dy)[] CardinalAndDiagonalChunkOffsets =
    [
        (1, 0), (-1, 0), (0, 1), (0, -1),
        (1, 1), (1, -1), (-1, 1), (-1, -1),
    ];

    bool TryChunkWalkLink(MacroNode a, MacroNode b)
    {
        if (_outEdges.TryGetValue(a.Key, out var edges) && edges.Any(e => e.To == b.Key && e.Kind == MacroEdgeKind.Walk))
            return true;

        foreach (var (ax, ay, bx, by) in SampleBorderPairs(a.Key, b.Key))
        {
            int az = _geo.GetHeight(ax, ay, a.AnchorZ);
            int bz = _geo.GetHeight(bx, by, b.AnchorZ);
            _geo.MoveCheck(ax, ay, az, bx, by, bz, out bool blocked);
            if (!blocked)
                return true;
        }

        return false;
    }

    static IEnumerable<(int Ax, int Ay, int Bx, int By)> SampleBorderPairs(MacroNodeKey a, MacroNodeKey b)
    {
        int aox = MacroChunk.ChunkOrigin(a.ChunkX);
        int aoy = MacroChunk.ChunkOrigin(a.ChunkY);
        int box = MacroChunk.ChunkOrigin(b.ChunkX);
        int boy = MacroChunk.ChunkOrigin(b.ChunkY);
        if (a.ChunkX == b.ChunkX && Math.Abs(a.ChunkY - b.ChunkY) == 1)
        {
            int y = a.ChunkY < b.ChunkY ? aoy + MacroChunk.Size - 1 : aoy;
            for (int t = BorderSampleStep; t < MacroChunk.Size; t += BorderSampleStep)
                yield return (aox + t, y, box + t, y);
        }
        else if (a.ChunkY == b.ChunkY && Math.Abs(a.ChunkX - b.ChunkX) == 1)
        {
            int x = a.ChunkX < b.ChunkX ? aox + MacroChunk.Size - 1 : aox;
            for (int t = BorderSampleStep; t < MacroChunk.Size; t += BorderSampleStep)
                yield return (x, aoy + t, x, boy + t);
        }
        else if (Math.Abs(a.ChunkX - b.ChunkX) == 1 && Math.Abs(a.ChunkY - b.ChunkY) == 1)
        {
            int cornerAx = a.ChunkX < b.ChunkX ? aox + MacroChunk.Size - 1 : aox;
            int cornerAy = a.ChunkY < b.ChunkY ? aoy + MacroChunk.Size - 1 : aoy;
            int cornerBx = b.ChunkX < a.ChunkX ? box + MacroChunk.Size - 1 : box;
            int cornerBy = b.ChunkY < a.ChunkY ? boy + MacroChunk.Size - 1 : boy;
            yield return (cornerAx, cornerAy, cornerBx, cornerBy);
        }
    }

    void AddWalkEdge(MacroNodeKey from, MacroNodeKey to, float cost)
    {
        if (!_outEdges.TryGetValue(from, out var list))
            return;
        for (int i = 0; i < list.Count; i++)
        {
            var e = list[i];
            if (e.To != to || e.Kind != MacroEdgeKind.Walk)
                continue;
            if (e.WalkCost <= cost)
                return;
            list.RemoveAt(i);
            break;
        }

        list.Add(new MacroGraphEdge(to, MacroEdgeKind.Walk, cost, null));
    }

    MacroNodeKey ResolveGatekeeperEndpoint(int x, int y, int z, MacroNodeKey fallback)
    {
        if (!_geo.HasGeo(x, y))
            return fallback;
        int layer = _geo.ResolveLayerIndex(x, y, z);
        return new MacroNodeKey(MacroChunk.ToChunk(x), MacroChunk.ToChunk(y), layer);
    }

    void EnsureGatekeeperLinks()
    {
        if (_gatekeepersLinked || _gatekeeperEdges.Count == 0)
            return;

        lock (_gate)
        {
            if (_gatekeepersLinked)
                return;
            foreach (var gk in _gatekeeperEdges)
            {
                TryMaterializeChunk(gk.From.ChunkX, gk.From.ChunkY, out _);
                TryMaterializeChunk(gk.To.ChunkX, gk.To.ChunkY, out _);
                MacroNodeKey from = ResolveGatekeeperEndpoint(gk.SpawnX, gk.SpawnY, gk.SpawnZ, gk.From);
                MacroNodeKey to = ResolveGatekeeperEndpoint(gk.DestX, gk.DestY, gk.DestZ, gk.To);
                if (!_nodes.ContainsKey(from) || !_nodes.ContainsKey(to))
                    continue;
                if (!_outEdges.TryGetValue(from, out var list))
                    continue;
                if (list.Any(e => e.Kind == MacroEdgeKind.GatekeeperTeleport && e.Gatekeeper?.DestinationId == gk.DestinationId
                        && e.Gatekeeper.GatekeeperNpcId == gk.GatekeeperNpcId))
                    continue;
                float walkToGate = Motors.MotorGeometry.Distance2d(
                    _nodes[from].AnchorX,
                    _nodes[from].AnchorY,
                    gk.SpawnX,
                    gk.SpawnY);
                float cost = walkToGate
                    + TeleportOverheadWalkUnits
                    + gk.QuotedAdenaFee * AdenaEquivalentWalkUnits;
                list.Add(new MacroGraphEdge(to, MacroEdgeKind.GatekeeperTeleport, cost, gk));
            }

            _gatekeepersLinked = true;
        }
    }

    internal void InjectNodeForTests(MacroNode node, IReadOnlyList<MacroGraphEdge>? outEdges = null)
    {
        lock (_gate)
        {
            _nodes[node.Key] = node;
            _outEdges[node.Key] = outEdges?.ToList() ?? [];
        }
    }
}