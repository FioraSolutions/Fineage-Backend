using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Fineage.Zone.World;

namespace Fineage.Zone.Diagnostics;

/// <summary>
/// Diagnostics-only movement trace for Fineage#2972. Off unless <c>FINEAGE_ZONE_MOVE_TRACE_2972=1</c>.
/// Events are buffered in memory and flushed to a file on shutdown (no per-tick disk I/O).
/// </summary>
public static class ZoneMoveTrace2972
{
    public const string Variable = "FINEAGE_ZONE_MOVE_TRACE_2972";
    public const string FileVariable = "FINEAGE_ZONE_MOVE_TRACE_2972_FILE";

    const int DefaultCapacity = 32_768;

    static readonly object Gate = new();
    static readonly List<string> Buffer = new(DefaultCapacity);
    static int _dropped;

    public static bool Enabled { get; set; } = ResolveEnabled(Environment.GetEnvironmentVariable(Variable));

    public static int BufferedEventCount
    {
        get
        {
            lock (Gate)
                return Buffer.Count;
        }
    }

    public static int DroppedEventCount => Volatile.Read(ref _dropped);

    public static bool ResolveEnabled(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Trim() is "1" or "true" or "on" or "yes";

    public static long UtcMs() => DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

    public static long MonotonicMs() => Stopwatch.GetElapsedTime(0).TotalMilliseconds is var ms and >= 0
        ? (long)ms
        : Environment.TickCount64;

    public static void Record(string eventName, params (string Key, object? Value)[] fields)
    {
        if (!Enabled)
            return;

        var sb = new StringBuilder(160 + fields.Length * 24);
        sb.Append("{\"utcMs\":").Append(UtcMs())
            .Append(",\"monoMs\":").Append(MonotonicMs())
            .Append(",\"ev\":\"").Append(eventName).Append('"');
        foreach (var (key, value) in fields)
            AppendJsonField(sb, key, value);
        sb.Append('}');

        lock (Gate)
        {
            if (Buffer.Count >= DefaultCapacity)
            {
                Interlocked.Increment(ref _dropped);
                Buffer.RemoveAt(0);
            }

            Buffer.Add(sb.ToString());
        }
    }

    static void AppendJsonField(StringBuilder sb, string key, object? value)
    {
        sb.Append(",\"").Append(key).Append("\":");
        switch (value)
        {
            case null:
                sb.Append("null");
                break;
            case bool b:
                sb.Append(b ? "true" : "false");
                break;
            case int or long or uint or ulong or short or byte:
                sb.Append(value);
                break;
            case float f:
                sb.Append(f.ToString("G9", System.Globalization.CultureInfo.InvariantCulture));
                break;
            case double d:
                sb.Append(d.ToString("G9", System.Globalization.CultureInfo.InvariantCulture));
                break;
            case string s:
                sb.Append('"').Append(JsonEncodedText.Encode(s).ToString()).Append('"');
                break;
            default:
                sb.Append('"').Append(JsonEncodedText.Encode(value.ToString() ?? "").ToString()).Append('"');
                break;
        }
    }

    internal static (float Speed, bool RunSpeedModified, bool WalkSpeedModified) SpeedSnapshot(ZoneEntity e)
    {
        float speed = ZoneWorld.MoveSpeedOf(e);
        bool runMod = e.BaseRunSpeed > 0 && Math.Abs(e.RunSpeed - e.BaseRunSpeed) > 0.01f;
        bool walkMod = e.BaseWalkSpeed > 0 && Math.Abs(e.WalkSpeed - e.BaseWalkSpeed) > 0.01f;
        return (speed, runMod, walkMod);
    }

    internal static void RecordTimedSegmentStart(ZoneEntity e, int originX, int originY, int originZ, int destX, int destY, int destZ, int pathQueued)
    {
        if (!Enabled)
            return;
        var (speed, runMod, walkMod) = SpeedSnapshot(e);
        Record("timed_segment_start",
            ("obj", e.ObjectId),
            ("ox", originX), ("oy", originY), ("oz", originZ),
            ("dx", destX), ("dy", destY), ("dz", destZ),
            ("running", e.Running),
            ("speed", speed),
            ("runSpdBuff", runMod),
            ("walkSpdBuff", walkMod),
            ("pathQ", pathQueued));
    }

    internal static void RecordTimedStop(ZoneEntity e, bool wasMoving, string reason)
    {
        if (!Enabled)
            return;
        var (speed, runMod, walkMod) = SpeedSnapshot(e);
        Record("timed_stop",
            ("obj", e.ObjectId),
            ("x", e.X), ("y", e.Y), ("z", e.Z),
            ("wasMoving", wasMoving),
            ("reason", reason),
            ("speed", speed),
            ("runSpdBuff", runMod),
            ("walkSpdBuff", walkMod));
    }

    internal static void RecordArrival(ZoneEntity e, long now)
    {
        if (!Enabled)
            return;
        var (speed, runMod, walkMod) = SpeedSnapshot(e);
        Record("arrival",
            ("obj", e.ObjectId),
            ("x", e.X), ("y", e.Y), ("z", e.Z),
            ("t", now),
            ("speed", speed),
            ("runSpdBuff", runMod),
            ("walkSpdBuff", walkMod));
    }

    internal static void RecordSegmentLeg(ZoneEntity e, int destX, int destY, int destZ, int pathRemaining)
    {
        if (!Enabled)
            return;
        var (speed, runMod, walkMod) = SpeedSnapshot(e);
        Record("segment_leg",
            ("obj", e.ObjectId),
            ("x", e.X), ("y", e.Y), ("z", e.Z),
            ("dx", destX), ("dy", destY), ("dz", destZ),
            ("pathQ", pathRemaining),
            ("speed", speed),
            ("runSpdBuff", runMod),
            ("walkSpdBuff", walkMod));
    }

    internal static void RecordApproach(ZoneEntity player, ZoneEntity target, string outcome, long etaMs, bool repath)
    {
        if (!Enabled)
            return;
        var (speed, runMod, walkMod) = SpeedSnapshot(player);
        Record(repath ? "approach_repath" : "approach",
            ("obj", player.ObjectId),
            ("tgt", target.ObjectId),
            ("outcome", outcome),
            ("etaMs", etaMs),
            ("x", player.X), ("y", player.Y),
            ("moveDestX", player.MoveDestX), ("moveDestY", player.MoveDestY),
            ("pathQ", player.MovePath.Count),
            ("moveActive", player.MoveActive),
            ("speed", speed),
            ("runSpdBuff", runMod),
            ("walkSpdBuff", walkMod));
    }

    internal static void RecordValidatePosition(
        int objectId,
        int clientX,
        int clientY,
        int clientZ,
        int serverX,
        int serverY,
        int serverZ,
        int dxy,
        int dz,
        double allowXy,
        bool drifted,
        uint? reqSeq)
    {
        if (!Enabled)
            return;
        var fields = new List<(string, object?)>
        {
            ("obj", objectId),
            ("cx", clientX), ("cy", clientY), ("cz", clientZ),
            ("sx", serverX), ("sy", serverY), ("sz", serverZ),
            ("dxy", dxy), ("dz", dz),
            ("allowXy", allowXy),
            ("drifted", drifted),
        };
        if (reqSeq is { } seq)
            fields.Add(("seq", seq));
        Record(drifted ? "validate_drift" : "validate_ok", fields.ToArray());
    }

    internal static void RecordMoveStateBroadcast(
        int moverObjectId,
        int originX,
        int originY,
        int originZ,
        int destX,
        int destY,
        int destZ,
        bool running,
        int watcherCount,
        bool stop)
    {
        if (!Enabled)
            return;
        Record(stop ? "move_state_stop" : "move_state",
            ("obj", moverObjectId),
            ("ox", originX), ("oy", originY), ("oz", originZ),
            ("dx", destX), ("dy", destY), ("dz", destZ),
            ("running", running),
            ("watchers", watcherCount));
    }

    internal static void RecordPositionCorrectionEmit(
        int objectId,
        int x,
        int y,
        int z,
        int heading,
        int watcherCount,
        string channel,
        uint? reqSeq)
    {
        if (!Enabled)
            return;
        var fields = new List<(string, object?)>
        {
            ("obj", objectId),
            ("x", x), ("y", y), ("z", z),
            ("heading", heading),
            ("watchers", watcherCount),
            ("channel", channel),
        };
        if (reqSeq is { } seq)
            fields.Add(("seq", seq));
        Record("position_correction", fields.ToArray());
    }

    public static string ResolveOutputPath()
    {
        string? configured = Environment.GetEnvironmentVariable(FileVariable);
        if (!string.IsNullOrWhiteSpace(configured))
            return configured.Trim();
        return Path.Combine(Directory.GetCurrentDirectory(), "zone-move-trace-2972.jsonl");
    }

    public static void FlushToFile(string? path = null)
    {
        if (!Enabled)
            return;
        string target = path ?? ResolveOutputPath();
        string[] lines;
        lock (Gate)
        {
            if (Buffer.Count == 0)
                return;
            lines = Buffer.ToArray();
            Buffer.Clear();
        }

        string? dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllLines(target, lines, Encoding.UTF8);
    }

    internal static void ClearForTests()
    {
        lock (Gate)
            Buffer.Clear();
        Volatile.Write(ref _dropped, 0);
    }
}