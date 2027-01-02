using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Fineage.QaBots.Navigation;

public sealed class NavigationHotspotStore
{
    public const int DefaultBucketSize = 256;
    public const int DefaultMaxBuckets = 2048;
    public const int DefaultMaxRecentSamplesPerBucket = 12;
    public const int DefaultMaxSampleRing = 16_384;

    static readonly JsonSerializerOptions JsonLineOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    readonly object _gate = new();
    readonly Dictionary<(int BucketX, int BucketY), HotspotBucket> _buckets = [];
    readonly LinkedList<(int BucketX, int BucketY)> _lru = new();
    readonly Dictionary<(int BucketX, int BucketY), LinkedListNode<(int BucketX, int BucketY)>> _lruIndex = [];
    readonly Queue<StuckLocationSample> _sampleRing;
    readonly int _bucketSize;
    readonly int _maxBuckets;
    readonly int _maxSamplesPerBucket;
    readonly int _maxSampleRing;
    long _nextSampleId = 1;
    int _totalEvents;
    int _totalRecovered;
    string? _jsonlPath;
    StreamWriter? _jsonlWriter;

    public NavigationHotspotStore(
        int bucketSize = DefaultBucketSize,
        int maxBuckets = DefaultMaxBuckets,
        int maxSamplesPerBucket = DefaultMaxRecentSamplesPerBucket,
        int maxSampleRing = DefaultMaxSampleRing,
        string? jsonlPath = null)
    {
        if (bucketSize <= 0)
            throw new ArgumentOutOfRangeException(nameof(bucketSize));
        if (maxBuckets <= 0)
            throw new ArgumentOutOfRangeException(nameof(maxBuckets));
        _bucketSize = bucketSize;
        _maxBuckets = maxBuckets;
        _maxSamplesPerBucket = maxSamplesPerBucket;
        _maxSampleRing = maxSampleRing;
        _sampleRing = new Queue<StuckLocationSample>(maxSampleRing);
        if (!string.IsNullOrWhiteSpace(jsonlPath))
            EnableJsonl(jsonlPath);
    }

    public int BucketSize => _bucketSize;

    public void EnableJsonl(string path)
    {
        lock (_gate)
        {
            if (string.Equals(_jsonlPath, path, StringComparison.Ordinal))
                return;
            _jsonlWriter?.Dispose();
            _jsonlPath = path;
            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);
            _jsonlWriter = new StreamWriter(
                new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read),
                Encoding.UTF8);
        }
    }

    public static string? ResolveDefaultJsonlPath()
    {
        string? dir = Environment.GetEnvironmentVariable("FINEAGE_QA_PANEL_SECRETS_FILE");
        if (!string.IsNullOrWhiteSpace(dir))
        {
            string? parent = Path.GetDirectoryName(dir);
            if (!string.IsNullOrEmpty(parent))
                return Path.Combine(parent, "navigation-stuck-hotspots.jsonl");
        }

        string? report = Environment.GetEnvironmentVariable("FINEAGE_QA_REPORT_DIR");
        if (!string.IsNullOrWhiteSpace(report))
            return Path.Combine(report, "navigation-stuck-hotspots.jsonl");
        return null;
    }

    public long Record(StuckLocationSample sample)
    {
        lock (_gate)
        {
            if (sample.Id == 0)
                sample = sample with { Id = _nextSampleId++ };
            else if (sample.Id >= _nextSampleId)
                _nextSampleId = sample.Id + 1;

            _totalEvents++;
            if (sample.Recovered)
                _totalRecovered++;

            EnqueueSampleRing(sample);
            MergeIntoBucket(sample);
            AppendJsonl(sample);
            return sample.Id;
        }
    }

    public bool MarkRecovered(long sampleId)
    {
        lock (_gate)
        {
            bool any = false;
            var updatedRing = new List<StuckLocationSample>(_sampleRing.Count);
            foreach (StuckLocationSample s in _sampleRing)
            {
                if (s.Id == sampleId && !s.Recovered)
                {
                    var u = s with { Recovered = true };
                    updatedRing.Add(u);
                    _totalRecovered++;
                    TouchBucketForSample(u);
                    AppendJsonl(u);
                    any = true;
                }
                else
                    updatedRing.Add(s);
            }

            if (any)
            {
                _sampleRing.Clear();
                foreach (StuckLocationSample s in updatedRing)
                    _sampleRing.Enqueue(s);
            }

            return any;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _buckets.Clear();
            _lru.Clear();
            _lruIndex.Clear();
            _sampleRing.Clear();
            _totalEvents = 0;
            _totalRecovered = 0;
            _nextSampleId = 1;
        }
    }

    public StuckHotspotQueryResult Query(StuckHotspotQuery query)
    {
        lock (_gate)
        {
            DateTimeOffset cutoff = DateTimeOffset.UtcNow - TimeSpan.FromMinutes(Math.Max(1, query.SinceMinutes));
            var buckets = _buckets.Values
                .Where(b => b.LastSeenUtc >= cutoff && b.Count >= Math.Max(1, query.MinCount))
                .OrderByDescending(b => b.Count)
                .ThenByDescending(b => b.LastSeenUtc)
                .Take(Math.Max(1, query.Limit))
                .Select(ToDto)
                .ToList();

            double recoveryRate = _totalEvents == 0 ? 0 : (double)_totalRecovered / _totalEvents;
            var topTiles = _buckets.Values
                .Where(b => b.LastSeenUtc >= cutoff)
                .GroupBy(b => (b.MapRegionX, b.MapRegionY))
                .Select(g => new StuckHotspotRegionStat(
                    L2MapTile.FormatLabel(g.First().CentroidX, g.First().CentroidY),
                    g.Key.MapRegionX,
                    g.Key.MapRegionY,
                    g.Sum(b => b.Count),
                    g.Sum(b => b.RecoveredCount)))
                .OrderByDescending(t => t.Count)
                .Take(10)
                .ToList();

            return new StuckHotspotQueryResult(
                new StuckHotspotSummary(_totalEvents, recoveryRate, topTiles),
                buckets);
        }
    }

    StuckHotspotBucketDto ToDto(HotspotBucket b)
    {
        string topReason = b.ReasonCounts.Count == 0
            ? ""
            : b.ReasonCounts.OrderByDescending(kv => kv.Value).First().Key;
        double recovery = b.Count == 0 ? 0 : (double)b.RecoveredCount / b.Count;
        int cx = b.Count == 0 ? 0 : (int)Math.Round((double)b.SumX / b.Count);
        int cy = b.Count == 0 ? 0 : (int)Math.Round((double)b.SumY / b.Count);
        int cz = b.Count == 0 ? 0 : (int)Math.Round((double)b.SumZ / b.Count);
        return new StuckHotspotBucketDto(
            L2MapTile.FormatLabel(cx, cy),
            b.MapRegionX,
            b.MapRegionY,
            b.BucketX,
            b.BucketY,
            cx,
            cy,
            cz,
            b.Count,
            b.RecoveredCount,
            recovery,
            topReason,
            new Dictionary<string, int>(b.ReasonCounts),
            b.LastSeenUtc,
            b.RecentSamples.Select(s => new[] { s.X, s.Y, s.Z }).ToList());
    }

    void EnqueueSampleRing(StuckLocationSample sample)
    {
        while (_sampleRing.Count >= _maxSampleRing)
            _sampleRing.Dequeue();
        _sampleRing.Enqueue(sample);
    }

    void MergeIntoBucket(StuckLocationSample sample)
    {
        (int bx, int by) = L2MapTile.SpatialBucket(sample.X, sample.Y, _bucketSize);
        if (!_buckets.TryGetValue((bx, by), out HotspotBucket? bucket))
        {
            bucket = new HotspotBucket
            {
                BucketX = bx,
                BucketY = by,
                MapRegionX = sample.MapRegionX,
                MapRegionY = sample.MapRegionY,
            };
            _buckets[(bx, by)] = bucket;
            TouchLru((bx, by));
            EvictIfOverCapacity();
        }
        else
            TouchLru((bx, by));

        bucket.Count++;
        if (sample.Recovered)
            bucket.RecoveredCount++;
        bucket.LastSeenUtc = sample.TimestampUtc;
        bucket.SumX += sample.X;
        bucket.SumY += sample.Y;
        bucket.SumZ += sample.Z;
        bucket.ReasonCounts.TryGetValue(sample.Reason, out int rc);
        bucket.ReasonCounts[sample.Reason] = rc + 1;
        bucket.RecentSamples.Add((sample.X, sample.Y, sample.Z));
        while (bucket.RecentSamples.Count > _maxSamplesPerBucket)
            bucket.RecentSamples.RemoveAt(0);
    }

    void TouchBucketForSample(StuckLocationSample sample)
    {
        (int bx, int by) = L2MapTile.SpatialBucket(sample.X, sample.Y, _bucketSize);
        if (!_buckets.TryGetValue((bx, by), out HotspotBucket? bucket))
            return;
        bucket.RecoveredCount++;
        TouchLru((bx, by));
    }

    void TouchLru((int X, int Y) key)
    {
        if (_lruIndex.TryGetValue(key, out LinkedListNode<(int X, int Y)>? node))
        {
            _lru.Remove(node);
            _lru.AddFirst(node);
            return;
        }

        var newNode = _lru.AddFirst(key);
        _lruIndex[key] = newNode;
    }

    void EvictIfOverCapacity()
    {
        while (_buckets.Count > _maxBuckets && _lru.Last is not null)
        {
            (int x, int y) = _lru.Last.Value;
            _lru.RemoveLast();
            _lruIndex.Remove((x, y));
            _buckets.Remove((x, y));
        }
    }

    void AppendJsonl(StuckLocationSample sample)
    {
        if (_jsonlWriter is null)
            return;
        string line = JsonSerializer.Serialize(sample, JsonLineOptions);
        _jsonlWriter.WriteLine(line);
        _jsonlWriter.Flush();
    }

    sealed class HotspotBucket
    {
        public int BucketX;
        public int BucketY;
        public int MapRegionX;
        public int MapRegionY;
        public int Count;
        public int RecoveredCount;
        public DateTimeOffset LastSeenUtc;
        public long SumX;
        public long SumY;
        public long SumZ;
        public Dictionary<string, int> ReasonCounts { get; } = new(StringComparer.Ordinal);
        public List<(int X, int Y, int Z)> RecentSamples { get; } = [];
        public int CentroidX => Count == 0 ? 0 : (int)(SumX / Count);
        public int CentroidY => Count == 0 ? 0 : (int)(SumY / Count);
    }
}

public sealed record StuckHotspotQuery(int SinceMinutes = 1440, int MinCount = 1, int Limit = 200);

public sealed record StuckHotspotSummary(
    int TotalStuckEvents,
    double RecoveryRate,
    IReadOnlyList<StuckHotspotRegionStat> TopRegions);

public sealed record StuckHotspotRegionStat(
    string TileLabel,
    int MapRegionX,
    int MapRegionY,
    int Count,
    int RecoveredCount);

public sealed record StuckHotspotBucketDto(
    string Tile,
    int MapRegionX,
    int MapRegionY,
    int BucketX,
    int BucketY,
    int CentroidX,
    int CentroidY,
    int CentroidZ,
    int Count,
    int RecoveredCount,
    double RecoveryRate,
    string TopReason,
    IReadOnlyDictionary<string, int> Reasons,
    DateTimeOffset LastSeenUtc,
    IReadOnlyList<int[]> SampleCoordinates);

public sealed record StuckHotspotQueryResult(
    StuckHotspotSummary Summary,
    IReadOnlyList<StuckHotspotBucketDto> Hotspots);