using Fineage.LoadTest.Travel;

namespace Fineage.QaBots.Director;

public static class QaDirectorKnownGatekeepers
{
    static readonly object Gate = new();
    static volatile IReadOnlySet<int> _ids = BuildFallback();

    public static IReadOnlySet<int> Ids => _ids;

    static HashSet<int> BuildFallback() =>
    [
        30006,
        30059,
        30080,
        30134,
        30146,
        30177,
        30233,
        30256,
        30320,
        30540,
        30576,
    ];

    public static void RefreshFromDataDir(string? dataDir)
    {
        if (string.IsNullOrWhiteSpace(dataDir))
            return;

        try
        {
            string resolved = GatekeeperDirectory.ResolveDataDir(dataDir);
            var directory = GatekeeperDirectory.Load(resolved);
            var set = new HashSet<int>(directory.NpcIds);
            if (set.Count == 0)
                return;
            lock (Gate)
                _ids = set;
        }
        catch
        {
            /* keep fallback anchors */
        }
    }
}