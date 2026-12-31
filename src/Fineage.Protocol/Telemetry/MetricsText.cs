using System.Globalization;
using System.Text;

namespace Fineage.Protocol.Telemetry;

public readonly record struct TrafficTotals(
    long Connections,
    int PlayersOnline,
    long FramesIn,
    long FramesOut,
    long BytesIn,
    long BytesOut,
    long PacketsRejected,
    long PacketsErrored,
    double HandlerMsSum,
    long HandlerCount,
    double TickMsSum,
    long TickCount);

public sealed class HistogramMetrics
{
    public double Sum { get; init; }
    public long Count { get; init; }
    public long[] CumulativeBuckets { get; init; } = [];
}

public sealed class EndpointMetrics
{
    public required string Endpoint { get; init; }
    public long Connections { get; init; }
    public long FramesIn { get; init; }
    public long FramesOut { get; init; }
    public long BytesIn { get; init; }
    public long BytesOut { get; init; }
    public long PacketsRejected { get; init; }
    public long PacketsErrored { get; init; }
    public long ConnectionsRejected { get; init; }
    public long ConnectionsTlsHandshakeFailed { get; init; }
    public long OutboundDropped { get; init; }
    public HistogramMetrics Handler { get; init; } = new();
    public HistogramMetrics SocketWriteMs { get; init; } = new();
    public HistogramMetrics SocketWriteBytes { get; init; } = new();
    public HistogramMetrics SocketWriteFrames { get; init; } = new();
}

public sealed class StageMetrics
{
    public required string Stage { get; init; }
    public HistogramMetrics Duration { get; init; } = new();
    public long Failures { get; init; }
}

public sealed class MetricsSnapshot
{
    public int PlayersOnline { get; init; }
    public int CommandIngressQueued { get; init; }
    public HistogramMetrics Tick { get; init; } = new();
    public HistogramMetrics EnterTry { get; init; } = new();
    public HistogramMetrics EnterTryAoiBind { get; init; } = new();
    public HistogramMetrics EnterPlan { get; init; } = new();
    public HistogramMetrics EnterSelf { get; init; } = new();
    public HistogramMetrics EnterKnownSnapshot { get; init; } = new();
    public HistogramMetrics EnterKnownEncode { get; init; } = new();
    public HistogramMetrics EnterPeerFanout { get; init; } = new();
    public HistogramMetrics EnterKnownEntities { get; init; } = new();
    public HistogramMetrics EnterKnownPlayers { get; init; } = new();
    public HistogramMetrics EnterFrames { get; init; } = new();
    public HistogramMetrics EnterBytes { get; init; } = new();
    public HistogramMetrics TickStepFanoutDrain { get; init; } = new();
    public HistogramMetrics CommandToMailboxes { get; init; } = new();
    public HistogramMetrics FanoutBatchProcess { get; init; } = new();
    public HistogramMetrics FanoutQueueOldestAge { get; init; } = new();
    public HistogramMetrics FanoutDispatchWait { get; init; } = new();
    public HistogramMetrics FanoutEnqueueToSocketWrite { get; init; } = new();
    public HistogramMetrics FanoutQueueDepth { get; init; } = new();
    public HistogramMetrics FanoutQueueWork { get; init; } = new();
    public HistogramMetrics FanoutEventsPerBatch { get; init; } = new();
    public HistogramMetrics FanoutRecipientsPerEvent { get; init; } = new();
    public HistogramMetrics FanoutQueueBytes { get; init; } = new();
    public HistogramMetrics OutboundQueueFrames { get; init; } = new();
    public HistogramMetrics OutboundQueueBytes { get; init; } = new();
    public HistogramMetrics OutboundQueueOldestAge { get; init; } = new();
    public HistogramMetrics PathfindNodes { get; init; } = new();
    public HistogramMetrics PathfindQueued { get; init; } = new();
    /// <summary>Per priority: how long a request waited before the stage took it.</summary>
    public IReadOnlyList<StageMetrics> PathfindWait { get; init; } = [];
    /// <summary>Per priority: age of the oldest request still queued at the end of a step.</summary>
    public IReadOnlyList<StageMetrics> PathfindOldestAge { get; init; } = [];
    /// <summary>Per priority: wait of requests dropped before the stage ever served them (kept apart from PathfindWait).</summary>
    public IReadOnlyList<StageMetrics> PathfindUnservedWait { get; init; } = [];
    /// <summary>
    /// Per priority: steps where that priority's request was left waiting by the node budget.
    /// </summary>
    public IReadOnlyDictionary<string, long> PathfindStarvedSteps { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    /// <summary>Per priority: route searches the stage actually started.</summary>
    public IReadOnlyDictionary<string, long> PathfindSearches { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public long PathfindNoRoute { get; init; }
    public long PathfindNoRouteCached { get; init; }
    /// <summary>Finished searches whose smoothed path was empty.</summary>
    public long PathfindEmptyPath { get; init; }
    /// <summary>Per outcome: server-driven approaches asked for.</summary>
    public IReadOnlyDictionary<string, long> ApproachAttempts { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    /// <summary>Approaches whose straight-line destination clipped back onto the origin.</summary>
    public long ApproachClippedToOrigin { get; init; }
    public long FanoutOverflow { get; init; }
    public long FanoutCoalesced { get; init; }
    public long FanoutShedVisual { get; init; }
    public long FanoutOverflowShed { get; init; }
    public long ReliableOverflow { get; init; }
    public long TickOverruns { get; init; }
    public long FanoutBacklogSoftExceeded { get; init; }
    public long FanoutBacklogEmergency { get; init; }
    public long OutboundSlowClientDisconnect { get; init; }
    public long OutboundShedBytes { get; init; }
    public long PathfindBudgetExhausted { get; init; }
    public long TicksSkipped { get; init; }
    public long RegionHandoffs { get; init; }
    public IReadOnlyDictionary<string, long> LedgerAdjustments { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public long LedgerFlushFailures { get; init; }
    public long LedgerInvariantViolations { get; init; }
    public int PersistPending { get; init; }
    public IReadOnlyDictionary<string, int> ActivationBacklog { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, int> ActivationBacklogMax { get; init; } = new Dictionary<string, int>(StringComparer.Ordinal);
    public double PersistOldestAgeMs { get; init; }
    public IReadOnlyDictionary<string, long> PersistSnapshots { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, long> FanoutDropped { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, long> OutboundLaneBlocked { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, long> OutboundLaneFull { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, long> OutboundLaneCoalesced { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public IReadOnlyDictionary<string, long> OutboundLaneEvicted { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public IReadOnlyList<StageMetrics> Stages { get; init; } = [];
    public IReadOnlyList<StageMetrics> CommandTimelinePhases { get; init; } = [];
    public IReadOnlyList<StageMetrics> CommandApplyByName { get; init; } = [];
    public IReadOnlyList<StageMetrics> CommandQueueWaitByClass { get; init; } = [];

    /// <summary>Durable write duration on a persist worker, by <c>kind</c> (snapshot, economy).</summary>
    public IReadOnlyList<StageMetrics> PersistWriteByKind { get; init; } = [];
    public HistogramMetrics CommandPlayerQueueDepth { get; init; } = new();
    public HistogramMetrics CommandQueueAge { get; init; } = new();
    public long CommandCoalesced { get; init; }
    public IReadOnlyDictionary<string, long> CommandRejected { get; init; } =
        new Dictionary<string, long>(StringComparer.Ordinal);
    public double TickMaxMs { get; init; }
    public double CommandQueueAgeMaxMs { get; init; }
    public double AgentCommandQueueOldestAgeMs { get; init; }
    public double WatchdogStallMaxMs { get; init; }
    public long WatchdogStalls { get; init; }

    /// <summary>#992: operational counters by instrument name, then by tag values (see <c>MetricsCollector.OperationalCounterTags</c>).</summary>
    public IReadOnlyDictionary<string, IReadOnlyDictionary<string, long>> OperationalCounters { get; init; } =
        new Dictionary<string, IReadOnlyDictionary<string, long>>(StringComparer.Ordinal);
    public int EconomyPersistPending { get; init; }
    public double EconomyPersistOldestAgeMs { get; init; }
    public HistogramMetrics FanoutDispatcherEnqueueWait { get; init; } = new();
    public HistogramMetrics FanoutStripeEnqueueWait { get; init; } = new();
    public IReadOnlyList<EndpointMetrics> Endpoints { get; init; } = [];
}

public static class MetricsText
{
    public static readonly double[] DurationBoundsMs =
    [
        0.5, 1, 2, 5, 10, 20, 25, 40, 50, 60, 80, 100, 120, 150, 180, 200, 220, 250, 300, 400, 500, 650, 750, 800,
        1000, 1500, 2000, 3000, 5000, 10000
    ];

    public static readonly double[] CountBounds =
        [0, 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1024, 2048, 4096, 8192];

    public static readonly double[] SocketWriteFrameBounds =
        [1, 2, 3, 4, 5, 6, 7, 8, 10, 12, 16, 24, 32, 48, 64];

    public static readonly double[] SocketWriteByteBounds =
        [128, 256, 512, 1024, 2048, 4096, 8192, 16384, 32768, 65536];

    public static TrafficTotals Totals(MetricsSnapshot snapshot)
    {
        long connections = 0;
        long framesIn = 0;
        long framesOut = 0;
        long bytesIn = 0;
        long bytesOut = 0;
        long rejected = 0;
        long errored = 0;
        double handlerSum = 0;
        long handlerCount = 0;
        foreach (EndpointMetrics endpoint in snapshot.Endpoints)
        {
            connections += endpoint.Connections;
            framesIn += endpoint.FramesIn;
            framesOut += endpoint.FramesOut;
            bytesIn += endpoint.BytesIn;
            bytesOut += endpoint.BytesOut;
            rejected += endpoint.PacketsRejected;
            errored += endpoint.PacketsErrored;
            handlerSum += endpoint.Handler.Sum;
            handlerCount += endpoint.Handler.Count;
        }

        return new TrafficTotals(
            connections,
            snapshot.PlayersOnline,
            framesIn,
            framesOut,
            bytesIn,
            bytesOut,
            rejected,
            errored,
            handlerSum,
            handlerCount,
            snapshot.Tick.Sum,
            snapshot.Tick.Count);
    }

    public static string FormatSummary(TrafficTotals previous, TrafficTotals current, double elapsedSeconds)
    {
        double inPps = Rate(current.FramesIn, previous.FramesIn, elapsedSeconds);
        double outPps = Rate(current.FramesOut, previous.FramesOut, elapsedSeconds);
        double tickAvg = Average(current.TickMsSum - previous.TickMsSum, current.TickCount - previous.TickCount);
        double handlerAvg = Average(current.HandlerMsSum - previous.HandlerMsSum, current.HandlerCount - previous.HandlerCount);
        return FormattableString.Invariant(
            $"fineage conn={current.Connections} online={current.PlayersOnline} in_pps={inPps:0.0} out_pps={outPps:0.0} bytes_in={Delta(current.BytesIn, previous.BytesIn)} bytes_out={Delta(current.BytesOut, previous.BytesOut)} tick_ms_avg={tickAvg:0.00} handler_ms_avg={handlerAvg:0.00} rejected={Delta(current.PacketsRejected, previous.PacketsRejected)} errored={Delta(current.PacketsErrored, previous.PacketsErrored)}");
    }

    public static double Rate(long current, long previous, double elapsedSeconds)
    {
        if (elapsedSeconds <= 0)
            return 0;
        long delta = current - previous;
        if (delta < 0)
            delta = 0;
        return delta / elapsedSeconds;
    }

    public static long Delta(long current, long previous)
    {
        long delta = current - previous;
        return delta < 0 ? 0 : delta;
    }

    public static double Average(double sumDelta, long countDelta)
    {
        if (countDelta <= 0 || sumDelta < 0 || double.IsNaN(sumDelta))
            return 0;
        return sumDelta / countDelta;
    }

    public static string Prometheus(MetricsSnapshot snapshot, double inPacketsPerSecond, double outPacketsPerSecond) =>
        Prometheus(snapshot, inPacketsPerSecond, outPacketsPerSecond, MetricsRole.Zone);

    /// <summary>
    /// The /metrics text for one process. <paramref name="role"/> scopes the families (#992): a login process does not
    /// export the zone's simulation, fan-out, pathfinding and ledger families, which it never records — before #992 it
    /// served them all as constant zeros, indistinguishable from a healthy zone.
    /// </summary>
    public static string Prometheus(MetricsSnapshot snapshot, double inPacketsPerSecond, double outPacketsPerSecond, MetricsRole role)
    {
        var sb = new StringBuilder(2048);
        AppendHelp(sb, "fineage_build_info", "Provenance of the loaded process: commit, configuration, module id (module id changes on every build)");
        sb.Append("# TYPE fineage_build_info gauge\n");
        sb.Append("fineage_build_info{commit=\"").Append(Escape(BuildInfo.Commit))
            .Append("\",configuration=\"").Append(Escape(BuildInfo.Configuration))
            .Append("\",module_id=\"").Append(Escape(BuildInfo.ModuleId))
            .Append("\",version=\"").Append(Escape(BuildInfo.InformationalVersion))
            .Append("\"} 1\n");
        AppendGauge(sb, "fineage_connections", "Open TCP sessions", snapshot.Endpoints, static e => e.Connections);
        AppendCounter(sb, "fineage_connections_rejected_total", "Accepts dropped because the process was at its connection cap", snapshot.Endpoints, static e => e.ConnectionsRejected);
        AppendCounter(
            sb,
            "fineage_connections_tls_handshake_failed_total",
            "Inbound TCP sessions closed because the TLS handshake failed or timed out",
            snapshot.Endpoints,
            static e => e.ConnectionsTlsHandshakeFailed);
        AppendCounter(sb, "fineage_frames_in_total", "Decoded inbound packets", snapshot.Endpoints, static e => e.FramesIn);
        AppendCounter(sb, "fineage_frames_out_total", "Outbound packets written to a session", snapshot.Endpoints, static e => e.FramesOut);
        AppendCounter(sb, "fineage_bytes_in_total", "Inbound packet bytes, including the frame header", snapshot.Endpoints, static e => e.BytesIn);
        AppendCounter(sb, "fineage_bytes_out_total", "Outbound packet bytes, including the frame header", snapshot.Endpoints, static e => e.BytesOut);
        AppendCounter(sb, "fineage_outbound_dropped_total", "Frames dropped because a session outbound queue was full", snapshot.Endpoints, static e => e.OutboundDropped);
        if (snapshot.FanoutDropped.Count > 0)
        {
            AppendHelp(sb, "fineage_fanout_dropped_total", "Fanout frames dropped under stripe/outbound backpressure");
            sb.Append("# TYPE fineage_fanout_dropped_total counter\n");
            foreach (KeyValuePair<string, long> pair in snapshot.FanoutDropped)
            {
                sb.Append("fineage_fanout_dropped_total{opcode_group=\"")
                    .Append(Escape(pair.Key))
                    .Append("\"} ")
                    .Append(pair.Value.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }
        }
        else
        {
            AppendCounterLine(sb, "fineage_fanout_dropped_total",
                "Fanout frames dropped under stripe/outbound backpressure", 0);
        }

        AppendCounter(sb, "fineage_packets_rejected_total", "Packets refused before normal handling", snapshot.Endpoints, static e => e.PacketsRejected);
        AppendCounter(sb, "fineage_packets_errored_total", "Packets that produced an error response or failed while handling", snapshot.Endpoints, static e => e.PacketsErrored);
        AppendHelp(sb, "fineage_packets_per_second", "Packet rate since the previous /metrics scrape by any client; use rate(fineage_frames_*_total) for dashboards");
        sb.Append("# TYPE fineage_packets_per_second gauge\n");
        sb.Append("fineage_packets_per_second{direction=\"in\"} ").Append(Num(inPacketsPerSecond)).Append('\n');
        sb.Append("fineage_packets_per_second{direction=\"out\"} ").Append(Num(outPacketsPerSecond)).Append('\n');
        AppendHistogram(sb, "fineage_handler_ms", "Packet handler duration", snapshot.Endpoints, static e => e.Handler, DurationBoundsMs);
        AppendHistogram(sb, "fineage_socket_write_ms", "TCP socket write duration for one outbound frame batch",
            snapshot.Endpoints, static e => e.SocketWriteMs, DurationBoundsMs);
        AppendHistogram(sb, "fineage_socket_write_bytes", "Bytes written in one socket write",
            snapshot.Endpoints, static e => e.SocketWriteBytes, SocketWriteByteBounds);
        AppendHistogram(sb, "fineage_socket_write_frames", "Frames combined in one socket write",
            snapshot.Endpoints, static e => e.SocketWriteFrames, SocketWriteFrameBounds);
        AppendLabeledStageHistograms(sb, "fineage_persist_write_ms", "kind",
            "Durable write duration on a persist worker", snapshot.PersistWriteByKind);
        if (role == MetricsRole.Zone)
        {
            AppendZone(sb, snapshot);
            AppendOperational(sb, snapshot);
        }

        AppendHealth(sb);
        AppendDisks(sb);
        AppendProcess(sb);
        return sb.ToString();
    }

    static void AppendZone(StringBuilder sb, MetricsSnapshot snapshot)
    {
        AppendHelp(sb, "fineage_tick_ms", "Zone simulation tick duration");
        sb.Append("# TYPE fineage_tick_ms histogram\n");
        AppendHistogramSamples(sb, "fineage_tick_ms", "", snapshot.Tick, DurationBoundsMs);
        AppendSingletonHistogram(sb, "fineage_tick_step_fanout_drain_ms",
            "Fan-out batch execution duration on the dispatcher worker", snapshot.TickStepFanoutDrain);
        AppendSingletonHistogram(sb, "fineage_command_to_mailboxes_ms",
            "Command commit to first outbound mailbox enqueue in a fan-out batch", snapshot.CommandToMailboxes);
        AppendSingletonHistogram(sb, "fineage_fanout_batch_process_ms",
            "Wall time to execute one sealed fan-out batch on the dispatcher worker", snapshot.FanoutBatchProcess);
        AppendSingletonHistogram(sb, "fineage_fanout_queue_oldest_age_ms",
            "Age of the oldest batch waiting in the fan-out dispatcher queue", snapshot.FanoutQueueOldestAge);
        AppendSingletonHistogram(sb, "fineage_fanout_dispatch_wait_ms",
            "Per batch: dispatcher hand-off until the worker picks it up", snapshot.FanoutDispatchWait);
        AppendSingletonHistogram(sb, "fineage_fanout_enqueue_to_socket_write_ms",
            "Per socket write: oldest fan-out frame's dispatcher hand-off until its socket write starts", snapshot.FanoutEnqueueToSocketWrite);
        AppendSingletonHistogram(sb, "fineage_fanout_queue_depth",
            "Depth of the fan-out dispatcher batch queue at sample time", snapshot.FanoutQueueDepth, CountBounds);
        AppendSingletonHistogram(sb, "fineage_fanout_queue_work",
            "Recipient send work waiting on the fan-out dispatcher at sample time", snapshot.FanoutQueueWork, CountBounds);
        AppendSingletonHistogram(sb, "fineage_fanout_events_per_batch",
            "Send actions executed per sealed batch", snapshot.FanoutEventsPerBatch, CountBounds);
        AppendSingletonHistogram(sb, "fineage_fanout_recipients_per_event",
            "Mailbox enqueues performed by one fan-out send", snapshot.FanoutRecipientsPerEvent, CountBounds);
        AppendSingletonHistogram(sb, "fineage_fanout_queue_bytes",
            "Encoded payload bytes in a sealed batch when it leaves the dispatcher queue", snapshot.FanoutQueueBytes, SocketWriteByteBounds);
        AppendSingletonHistogram(sb, "fineage_outbound_queue_frames",
            "Frames waiting on a connection when another frame is queued", snapshot.OutboundQueueFrames, SocketWriteFrameBounds);
        AppendSingletonHistogram(sb, "fineage_outbound_queue_bytes",
            "Bytes waiting on a connection when another frame is queued", snapshot.OutboundQueueBytes, SocketWriteByteBounds);
        AppendSingletonHistogram(sb, "fineage_outbound_queue_oldest_age_ms",
            "Age of the oldest frame included in one socket write", snapshot.OutboundQueueOldestAge);
        AppendSingletonHistogram(sb, "fineage_npc_pathfind_nodes",
            "Geo nodes the npc.paths stage expanded in one step", snapshot.PathfindNodes, CountBounds);
        AppendSingletonHistogram(sb, "fineage_npc_pathfind_queued",
            "Route requests still queued or running at the end of a step", snapshot.PathfindQueued, CountBounds);
        AppendLabeledStageHistograms(sb, "fineage_npc_pathfind_wait_ms", "priority",
            "Route request wait before the npc.paths stage took it", snapshot.PathfindWait);
        AppendLabeledStageHistograms(sb, "fineage_npc_pathfind_oldest_age_ms", "priority",
            "Age of the oldest route request still queued at the end of a step", snapshot.PathfindOldestAge);
        AppendLabeledStageHistograms(sb, "fineage_npc_pathfind_unserved_wait_ms", "priority",
            "Wait of a route request dropped before the npc.paths stage ever served it", snapshot.PathfindUnservedWait);
        AppendLabeledCounter(sb, "fineage_npc_pathfind_starved_steps_total",
            "Steps where a route request of that priority was left waiting by the node budget",
            "priority", snapshot.PathfindStarvedSteps);
        AppendCounterLine(sb, "fineage_npc_pathfind_budget_exhausted_total",
            "Steps where the npc.paths node budget ran out with routes still pending", snapshot.PathfindBudgetExhausted);
        AppendCounterLine(sb, "fineage_npc_pathfind_no_route_total",
            "Completed route searches that found no path from origin to destination", snapshot.PathfindNoRoute);
        AppendCounterLine(sb, "fineage_npc_pathfind_no_route_cached_total",
            "Route requests answered from the cached no-route result without running a search", snapshot.PathfindNoRouteCached);
        AppendLabeledCounter(sb, "fineage_npc_pathfind_searches_total",
            "Route searches the npc.paths stage actually started, by priority",
            "priority", snapshot.PathfindSearches);
        AppendCounterLine(sb, "fineage_npc_pathfind_empty_path_total",
            "Completed route searches whose smoothed path had no leg", snapshot.PathfindEmptyPath);
        AppendLabeledCounter(sb, "fineage_approach_attempts_total",
            "Server-driven approaches asked for, by outcome",
            "outcome", snapshot.ApproachAttempts);
        AppendCounterLine(sb, "fineage_approach_clipped_to_origin_total",
            "Approach attempts whose straight-line destination clipped back onto the origin",
            snapshot.ApproachClippedToOrigin);
        AppendCounterLine(sb, "fineage_fanout_overflow_total",
            "Sealed fan-out batches rejected because the dispatcher is closed", snapshot.FanoutOverflow);
        AppendCounterLine(sb, "fineage_coalesced_total",
            "Replaceable fan-out writes superseded before send", snapshot.FanoutCoalesced);
        AppendCounter(sb, "fineage_fanout_shed_visual_total",
            "Visual fan-out writes shed at seal time to keep a batch inside its send-work budget", snapshot.FanoutShedVisual);
        AppendCounter(sb, "fineage_fanout_overflow_shed_total",
            "Hand-offs that crossed the hard fan-out backlog and shed visual writes instead of growing the backlog",
            snapshot.FanoutOverflowShed);
        AppendCounterLine(sb, "fineage_reliable_overflow_total",
            "Reliable frames refused because a session outbound queue was full", snapshot.ReliableOverflow);
        AppendLane(sb, "fineage_outbound_lane_blocked_total",
            "Producer found a full fan-out stripe and did not wait", snapshot.OutboundLaneBlocked);
        AppendLane(sb, "fineage_outbound_lane_full_total",
            "Mailbox budget refused a frame or snapshot", snapshot.OutboundLaneFull);
        AppendLane(sb, "fineage_outbound_lane_coalesced_total",
            "Movement frame replaced a pending one for the same entity", snapshot.OutboundLaneCoalesced);
        AppendLane(sb, "fineage_outbound_lane_evicted_total",
            "Stale mailbox frame discarded", snapshot.OutboundLaneEvicted);
        AppendHelp(sb, "fineage_tick_overruns_total", "Simulation steps that took longer than the fixed step");
        sb.Append("# TYPE fineage_tick_overruns_total counter\n");
        sb.Append("fineage_tick_overruns_total ").Append(snapshot.TickOverruns.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendCounter(sb, "fineage_fanout_backlog_soft_exceeded_total",
            "Sealed fan-out batches enqueued while the dispatcher backlog was above its soft limit", snapshot.FanoutBacklogSoftExceeded);
        AppendCounter(sb, "fineage_fanout_backlog_emergency_total",
            "Sealed fan-out batches enqueued while the dispatcher backlog was above its hard limit", snapshot.FanoutBacklogEmergency);
        AppendCounter(sb, "fineage_outbound_slow_client_disconnect_total",
            "Connections closed because their outbound mailbox stayed above the hard byte limit", snapshot.OutboundSlowClientDisconnect);
        AppendCounter(sb, "fineage_outbound_shed_bytes_total",
            "Low-priority outbound bytes dropped or coalesced away to keep a mailbox inside its byte budget", snapshot.OutboundShedBytes);
        AppendHelp(sb, "fineage_tick_skipped_total", "Simulation ticks a late step jumped over");
        sb.Append("# TYPE fineage_tick_skipped_total counter\n");
        sb.Append("fineage_tick_skipped_total ").Append(snapshot.TicksSkipped.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendHelp(sb, "fineage_region_handoffs_total", "Entities handed to another region at the end of a step");
        sb.Append("# TYPE fineage_region_handoffs_total counter\n");
        sb.Append("fineage_region_handoffs_total ").Append(snapshot.RegionHandoffs.ToString(CultureInfo.InvariantCulture)).Append('\n');
        if (snapshot.LedgerAdjustments.Count > 0)
        {
            AppendHelp(sb, "fineage_ledger_adjustments_total", "Alignment adjustments before a ledger move");
            sb.Append("# TYPE fineage_ledger_adjustments_total counter\n");
            foreach (var pair in snapshot.LedgerAdjustments)
            {
                sb.Append("fineage_ledger_adjustments_total{move_kind=\"")
                    .Append(Escape(pair.Key))
                    .Append("\"} ")
                    .Append(pair.Value.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }
        }

        if (snapshot.PersistSnapshots.Count > 0)
        {
            AppendHelp(sb, "fineage_persist_snapshots_total", "Non-economic character snapshots");
            sb.Append("# TYPE fineage_persist_snapshots_total counter\n");
            foreach (var pair in snapshot.PersistSnapshots)
            {
                sb.Append("fineage_persist_snapshots_total{result=\"")
                    .Append(Escape(pair.Key))
                    .Append("\"} ")
                    .Append(pair.Value.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }
        }

        AppendHelp(sb, "fineage_ledger_flush_failures_total", "Auditable economy ledger flush failures");
        sb.Append("# TYPE fineage_ledger_flush_failures_total counter\n");
        sb.Append("fineage_ledger_flush_failures_total ")
            .Append(snapshot.LedgerFlushFailures.ToString(CultureInfo.InvariantCulture))
            .Append('\n');
        AppendHelp(sb, "fineage_ledger_invariant_violations_total", "Auditable economy ledger invariant violations");
        sb.Append("# TYPE fineage_ledger_invariant_violations_total counter\n");
        sb.Append("fineage_ledger_invariant_violations_total ")
            .Append(snapshot.LedgerInvariantViolations.ToString(CultureInfo.InvariantCulture))
            .Append('\n');

        AppendLabeledStageHistograms(sb, "fineage_command_timeline_ms", "phase",
            "Elapsed time between command lifecycle phases", snapshot.CommandTimelinePhases);
        AppendLabeledStageHistograms(sb, "fineage_command_apply_ms", "command",
            "Single command apply duration", snapshot.CommandApplyByName);
        AppendLabeledStageHistograms(sb, "fineage_command_queue_wait_ms", "class",
            "Ingress queue wait before dequeue", snapshot.CommandQueueWaitByClass);
        AppendSingletonHistogram(sb, "fineage_command_queue_depth",
            "Per-player ingress queue depth", snapshot.CommandPlayerQueueDepth, CountBounds);
        AppendSingletonHistogram(sb, "fineage_command_queue_age_ms",
            "Age of the oldest command in a player's ingress queue", snapshot.CommandQueueAge);
        AppendCounterLine(sb, "fineage_command_coalesced_total",
            "Pending movement commands collapsed into a later movement command", snapshot.CommandCoalesced);
        if (snapshot.CommandRejected.Count == 0)
        {
            AppendCounterLine(sb, "fineage_command_rejected_total",
                "Commands refused by ingress admission", 0);
        }
        else
        {
            AppendHelp(sb, "fineage_command_rejected_total", "Commands refused by ingress admission");
            sb.Append("# TYPE fineage_command_rejected_total counter\n");
            foreach (var pair in snapshot.CommandRejected)
            {
                sb.Append("fineage_command_rejected_total{reason=\"")
                    .Append(Escape(pair.Key))
                    .Append("\"} ")
                    .Append(pair.Value.ToString(CultureInfo.InvariantCulture))
                    .Append('\n');
            }
        }

        AppendHelp(sb, "fineage_tick_max_ms", "Longest simulation step, including one still running. Not a histogram bucket edge.");
        sb.Append("# TYPE fineage_tick_max_ms gauge\n");
        sb.Append("fineage_tick_max_ms ").Append(Num(snapshot.TickMaxMs)).Append('\n');
        AppendHelp(sb, "fineage_command_queue_age_max_ms", "Longest per-player ingress queue age observed");
        sb.Append("# TYPE fineage_command_queue_age_max_ms gauge\n");
        sb.Append("fineage_command_queue_age_max_ms ").Append(Num(snapshot.CommandQueueAgeMaxMs)).Append('\n');
        AppendHelp(sb, "fineage_agent_command_queue_oldest_age_ms", "Age of the oldest queued AI command, or 0 when none are waiting");
        sb.Append("# TYPE fineage_agent_command_queue_oldest_age_ms gauge\n");
        sb.Append("fineage_agent_command_queue_oldest_age_ms ").Append(Num(snapshot.AgentCommandQueueOldestAgeMs)).Append('\n');
        AppendHelp(sb, "fineage_step_watchdog_stall_max_ms", "Longest watchdog-detected simulation stall");
        sb.Append("# TYPE fineage_step_watchdog_stall_max_ms gauge\n");
        sb.Append("fineage_step_watchdog_stall_max_ms ").Append(Num(snapshot.WatchdogStallMaxMs)).Append('\n');
        AppendHelp(sb, "fineage_step_watchdog_stalls", "Watchdog episodes of a simulation step that had not returned");
        sb.Append("# TYPE fineage_step_watchdog_stalls gauge\n");
        sb.Append("fineage_step_watchdog_stalls ").Append(snapshot.WatchdogStalls.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendStages(sb, snapshot.Stages);
        AppendEnterHistograms(sb, snapshot);
        AppendHelp(sb, "fineage_zone_online", "Players currently in a zone simulation");
        sb.Append("# TYPE fineage_zone_online gauge\n");
        sb.Append("fineage_zone_online ").Append(snapshot.PlayersOnline.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendHelp(sb, "fineage_command_ingress_queued", "Player commands waiting for the next simulation drain");
        sb.Append("# TYPE fineage_command_ingress_queued gauge\n");
        sb.Append("fineage_command_ingress_queued ").Append(snapshot.CommandIngressQueued.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendHelp(sb, "fineage_persist_pending", "Character and pet snapshots waiting to be written, including the one in flight");
        sb.Append("# TYPE fineage_persist_pending gauge\n");
        sb.Append("fineage_persist_pending ").Append(snapshot.PersistPending.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendKindGauge(sb, "fineage_npc_activation_backlog", "NPC work waiting for its per-tick budget", snapshot.ActivationBacklog);
        AppendKindGauge(sb, "fineage_npc_activation_backlog_max", "Largest per-tick-budget NPC backlog since start", snapshot.ActivationBacklogMax);
        AppendHelp(sb, "fineage_persist_oldest_age_ms", "Age of the oldest character or pet snapshot that has not been written");
        sb.Append("# TYPE fineage_persist_oldest_age_ms gauge\n");
        sb.Append("fineage_persist_oldest_age_ms ").Append(Num(snapshot.PersistOldestAgeMs)).Append('\n');
    }

    /// <summary>#992: Prometheus family, help and tag names of each operational counter instrument.</summary>
    internal static readonly IReadOnlyList<(string Instrument, string Family, string Help)> OperationalCounters =
    [
        ("fineage.data.silent_fallback", "fineage_data_silent_fallback_total", "Silent fallbacks of required game data; target is zero"),
        ("fineage.appearing.rate_limited", "fineage_appearing_rate_limited_total",
            "Client Appearing (0x30) requests dropped by per-session burst cap"),
        ("fineage.fanout.reliable.audience_shed", "fineage_fanout_reliable_audience_shed_total",
            "Sealed batches whose recipients above the retained-work limit were disconnected instead of growing the queue"),
        ("fineage.state.audit_issues", "fineage_state_audit_issues_total",
            "Startup stored-state audit findings (saved state vs data catalogs, replayed ledger and world-state documents)"),
        ("fineage.economy.persist.batches", "fineage_economy_persist_batches_total", "Economy durable commits (ledger rows, bags, world state)"),
        ("fineage.economy.persist.failures", "fineage_economy_persist_failures_total", "Economy durable commits that threw and were put back for retry"),
        ("fineage.economy.reconcile.runs", "fineage_economy_reconcile_runs_total", "Ledger vs store vs live world reconciliations"),
        ("fineage.economy.reconcile.violations", "fineage_economy_reconcile_violations_total", "Findings of those reconciliations; target is zero"),
        ("fineage.zone.command.rejections", "fineage_zone_command_rejections_total",
            "Commands refused by ingress admission or apply (labels source, reason)"),
        ("fineage.accounts.sim_thread_postgres_access", "fineage_accounts_sim_thread_postgres_access_total",
            "IAccountStore Postgres pool opens observed on the zone simulation thread (#1589a diagnostic)"),
    ];

    static void AppendOperational(StringBuilder sb, MetricsSnapshot snapshot)
    {
        foreach (var (instrument, family, help) in OperationalCounters)
        {
            string[] tagNames = MetricsCollector.OperationalCounterTags[instrument];
            AppendHelp(sb, family, help);
            sb.Append("# TYPE ").Append(family).Append(" counter\n");
            snapshot.OperationalCounters.TryGetValue(instrument, out var series);
            if (tagNames.Length == 0)
            {
                sb.Append(family).Append(' ').Append((series?.GetValueOrDefault("") ?? 0).ToString(CultureInfo.InvariantCulture)).Append('\n');
                continue;
            }

            if (series == null)
                continue;
            foreach (var (key, value) in series)
            {
                string[] values = key.Split('\u001f');
                sb.Append(family).Append('{');
                for (int i = 0; i < tagNames.Length; i++)
                {
                    if (i > 0)
                        sb.Append(',');
                    sb.Append(tagNames[i]).Append("=\"").Append(Escape(i < values.Length ? values[i] : "")).Append('"');
                }

                sb.Append("} ").Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
            }
        }

        AppendHelp(sb, "fineage_economy_persist_pending", "Economy commit batches waiting on the persist worker, including the one in flight");
        sb.Append("# TYPE fineage_economy_persist_pending gauge\n");
        sb.Append("fineage_economy_persist_pending ").Append(snapshot.EconomyPersistPending.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendHelp(sb, "fineage_economy_persist_oldest_age_ms", "Age of the oldest economy commit batch not yet durable");
        sb.Append("# TYPE fineage_economy_persist_oldest_age_ms gauge\n");
        sb.Append("fineage_economy_persist_oldest_age_ms ").Append(Num(snapshot.EconomyPersistOldestAgeMs)).Append('\n');
        AppendSingletonHistogram(sb, "fineage_fanout_dispatcher_enqueue_wait_ms",
            "Simulation thread time handing a sealed fan-out batch to the dispatcher", snapshot.FanoutDispatcherEnqueueWait);
        AppendSingletonHistogram(sb, "fineage_fanout_stripe_enqueue_wait_ms",
            "Stripe worker time enqueueing one connection fan-out frame", snapshot.FanoutStripeEnqueueWait);
    }

    /// <summary>#992: liveness, readiness and every readiness check as 0/1 gauges, evaluated at scrape time.</summary>
    static void AppendHealth(StringBuilder sb)
    {
        if (FineageTelemetry.Health is not { } board)
            return;
        var live = board.Liveness();
        var ready = board.Readiness();
        AppendHelp(sb, "fineage_health_live", "1 when every liveness check passes (the /health/live contract)");
        sb.Append("# TYPE fineage_health_live gauge\n");
        sb.Append("fineage_health_live ").Append(live.Ok ? '1' : '0').Append('\n');
        AppendHelp(sb, "fineage_health_ready", "1 when every boot stage completed and every readiness probe passes (the /health/ready contract)");
        sb.Append("# TYPE fineage_health_ready gauge\n");
        sb.Append("fineage_health_ready ").Append(ready.Ok ? '1' : '0').Append('\n');
        AppendHelp(sb, "fineage_health_check", "1 when that readiness check (boot stage or probe) passes");
        sb.Append("# TYPE fineage_health_check gauge\n");
        foreach (var check in ready.Checks)
            sb.Append("fineage_health_check{check=\"").Append(Escape(check.Name)).Append("\"} ").Append(check.Ok ? '1' : '0').Append('\n');
    }

    /// <summary>#992: free and total bytes of each registered directory's file system.</summary>
    static void AppendDisks(StringBuilder sb)
    {
        var paths = FineageTelemetry.DiskPaths();
        if (paths.Count == 0)
            return;
        var rows = new List<(string Label, bool Ok, long Free, long Size)>(paths.Count);
        foreach (var (label, path) in paths)
        {
            try
            {
                var drive = new DriveInfo(path);
                rows.Add((label, true, drive.AvailableFreeSpace, drive.TotalSize));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                rows.Add((label, false, 0, 0));
            }
        }

        AppendHelp(sb, "fineage_disk_probe_ok", "1 when the file system of that directory could be read");
        sb.Append("# TYPE fineage_disk_probe_ok gauge\n");
        foreach (var row in rows)
            sb.Append("fineage_disk_probe_ok{path=\"").Append(Escape(row.Label)).Append("\"} ").Append(row.Ok ? '1' : '0').Append('\n');
        AppendHelp(sb, "fineage_disk_free_bytes", "Bytes available to this process on the file system of that directory");
        sb.Append("# TYPE fineage_disk_free_bytes gauge\n");
        foreach (var row in rows.Where(r => r.Ok))
            sb.Append("fineage_disk_free_bytes{path=\"").Append(Escape(row.Label)).Append("\"} ").Append(row.Free.ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendHelp(sb, "fineage_disk_size_bytes", "Total bytes of the file system of that directory");
        sb.Append("# TYPE fineage_disk_size_bytes gauge\n");
        foreach (var row in rows.Where(r => r.Ok))
            sb.Append("fineage_disk_size_bytes{path=\"").Append(Escape(row.Label)).Append("\"} ").Append(row.Size.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    /// <summary>
    /// #992: process memory, CPU, GC and thread-pool state, read at scrape time (Prometheus client naming). The readers
    /// are the cheap ones: <see cref="Environment.WorkingSet"/> and <see cref="Environment.CpuUsage"/> instead of a
    /// <see cref="System.Diagnostics.Process"/> snapshot, which allocates about 150 KB per scrape on Linux.
    /// </summary>
    static void AppendProcess(StringBuilder sb)
    {
        AppendRaw(sb, "process_resident_memory_bytes", "gauge", "Resident set size", Environment.WorkingSet);
        AppendRaw(sb, "process_cpu_seconds_total", "counter", "User and system CPU time", Environment.CpuUsage.TotalTime.TotalSeconds);
        AppendRaw(sb, "process_start_time_seconds", "gauge", "Process start, unix seconds", ProcessStartUnixSeconds);
        AppendRaw(sb, "process_threads", "gauge", "Operating system threads", OperatingSystemThreads());
        AppendHelp(sb, "dotnet_gc_collections_total", "Garbage collections by generation");
        sb.Append("# TYPE dotnet_gc_collections_total counter\n");
        for (int generation = 0; generation <= GC.MaxGeneration; generation++)
            sb.Append("dotnet_gc_collections_total{generation=\"").Append(generation).Append("\"} ")
                .Append(GC.CollectionCount(generation).ToString(CultureInfo.InvariantCulture)).Append('\n');
        AppendRaw(sb, "dotnet_gc_allocated_bytes_total", "counter", "Bytes allocated on the managed heap since start", GC.GetTotalAllocatedBytes());
        AppendRaw(sb, "dotnet_gc_heap_size_bytes", "gauge", "Managed heap size after the last collection", GC.GetGCMemoryInfo().HeapSizeBytes);
        AppendRaw(sb, "dotnet_gc_pause_seconds_total", "counter", "Time the runtime paused threads for garbage collection", GC.GetTotalPauseDuration().TotalSeconds);
        AppendRaw(sb, "dotnet_threadpool_threads", "gauge", "Thread-pool threads", ThreadPool.ThreadCount);
        AppendRaw(sb, "dotnet_threadpool_queue_length", "gauge", "Work items queued on the thread pool", ThreadPool.PendingWorkItemCount);
    }

    static readonly double ProcessStartUnixSeconds = ReadProcessStart();

    static double ReadProcessStart()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return new DateTimeOffset(process.StartTime.ToUniversalTime()).ToUnixTimeMilliseconds() / 1000.0;
    }

    /// <summary>Linux: the entries of <c>/proc/self/task</c>; elsewhere the process snapshot's thread list.</summary>
    static int OperatingSystemThreads()
    {
        if (OperatingSystem.IsLinux())
        {
            int count = 0;
            foreach (string _ in Directory.EnumerateDirectories("/proc/self/task"))
                count++;
            return count;
        }

        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return process.Threads.Count;
    }

    static void AppendRaw(StringBuilder sb, string name, string type, string help, double value)
    {
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(' ').Append(type).Append('\n');
        sb.Append(name).Append(' ').Append(Num(value)).Append('\n');
    }

    static void AppendGauge(StringBuilder sb, string name, string help, IReadOnlyList<EndpointMetrics> endpoints, Func<EndpointMetrics, long> value)
    {
        if (!HasEndpoint(endpoints))
            return;
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(" gauge\n");
        foreach (EndpointMetrics endpoint in endpoints)
            sb.Append(name).Append("{endpoint=\"").Append(Escape(endpoint.Endpoint)).Append("\"} ")
                .Append(value(endpoint).ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    static void AppendCounter(StringBuilder sb, string name, string help, IReadOnlyList<EndpointMetrics> endpoints, Func<EndpointMetrics, long> value)
    {
        if (!HasEndpoint(endpoints))
            return;
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(" counter\n");
        foreach (EndpointMetrics endpoint in endpoints)
            sb.Append(name).Append("{endpoint=\"").Append(Escape(endpoint.Endpoint)).Append("\"} ")
                .Append(value(endpoint).ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    static void AppendHistogram(
        StringBuilder sb,
        string name,
        string help,
        IReadOnlyList<EndpointMetrics> endpoints,
        Func<EndpointMetrics, HistogramMetrics> histogram,
        double[] bounds)
    {
        if (!HasEndpoint(endpoints))
            return;
        bool any = false;
        foreach (EndpointMetrics endpoint in endpoints)
        {
            if (histogram(endpoint).Count > 0)
            {
                any = true;
                break;
            }
        }

        if (!any)
            return;
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(" histogram\n");
        foreach (EndpointMetrics endpoint in endpoints)
        {
            HistogramMetrics h = histogram(endpoint);
            if (h.Count == 0)
                continue;
            string labels = "endpoint=\"" + Escape(endpoint.Endpoint) + "\"";
            AppendHistogramSamples(sb, name, labels, h, bounds);
        }
    }

    static void AppendEnterHistograms(StringBuilder sb, MetricsSnapshot snapshot)
    {
        AppendSingletonHistogram(sb, "fineage_enter_try_ms", "TryEnter world join on the simulation thread", snapshot.EnterTry);
        AppendSingletonHistogram(sb, "fineage_enter_try_aoi_bind_ms", "TryEnter knownlist AOI bind on the simulation thread", snapshot.EnterTryAoiBind);
        AppendSingletonHistogram(sb, "fineage_enter_plan_ms", "Enter commit planning on the simulation thread", snapshot.EnterPlan);
        AppendSingletonHistogram(sb, "fineage_enter_self_projection_ms", "Enter self packet projection on the simulation thread", snapshot.EnterSelf);
        AppendSingletonHistogram(sb, "fineage_enter_known_snapshot_ms", "Enter knownlist snapshot on the simulation thread", snapshot.EnterKnownSnapshot);
        AppendSingletonHistogram(sb, "fineage_enter_known_encode_ms", "Enter knownlist NetCodec work off the simulation thread", snapshot.EnterKnownEncode);
        AppendSingletonHistogram(sb, "fineage_enter_peer_fanout_ms", "Enter peer fan-out encoding off the simulation thread", snapshot.EnterPeerFanout);
        AppendSingletonHistogram(sb, "fineage_enter_known_entities", "Known entities per enter", snapshot.EnterKnownEntities);
        AppendSingletonHistogram(sb, "fineage_enter_known_players", "Known players per enter", snapshot.EnterKnownPlayers);
        AppendSingletonHistogram(sb, "fineage_enter_frames", "Outbound frames per enter burst", snapshot.EnterFrames);
        AppendSingletonHistogram(sb, "fineage_enter_bytes", "Outbound bytes per enter burst", snapshot.EnterBytes);
    }

    static void AppendSingletonHistogram(StringBuilder sb, string name, string help, HistogramMetrics histogram) =>
        AppendSingletonHistogram(sb, name, help, histogram, DurationBoundsMs);

    static void AppendSingletonHistogram(StringBuilder sb, string name, string help, HistogramMetrics histogram, double[] bounds)
    {
        if (histogram.Count == 0)
            return;
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(" histogram\n");
        AppendHistogramSamples(sb, name, "", histogram, bounds);
    }

    static void AppendCounterLine(StringBuilder sb, string name, string help, long value)
    {
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(" counter\n");
        sb.Append(name).Append(' ').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    static void AppendLabeledStageHistograms(
        StringBuilder sb,
        string metric,
        string labelName,
        string help,
        IReadOnlyList<StageMetrics> rows)
    {
        if (rows.Count == 0)
            return;
        AppendHelp(sb, metric, help);
        sb.Append("# TYPE ").Append(metric).Append(" histogram\n");
        foreach (StageMetrics row in rows)
            AppendHistogramSamples(sb, metric, $"{labelName}=\"{Escape(row.Stage)}\"", row.Duration, DurationBoundsMs);
    }

    static void AppendStages(StringBuilder sb, IReadOnlyList<StageMetrics> stages)
    {
        if (stages.Count == 0)
            return;
        AppendHelp(sb, "fineage_tick_stage_ms", "Zone simulation stage duration");
        sb.Append("# TYPE fineage_tick_stage_ms histogram\n");
        foreach (StageMetrics stage in stages)
            AppendHistogramSamples(sb, "fineage_tick_stage_ms", "stage=\"" + Escape(stage.Stage) + "\"", stage.Duration, DurationBoundsMs);
        AppendHelp(sb, "fineage_tick_stage_failures_total", "Simulation stage or region bodies that threw");
        sb.Append("# TYPE fineage_tick_stage_failures_total counter\n");
        foreach (StageMetrics stage in stages)
            sb.Append("fineage_tick_stage_failures_total{stage=\"").Append(Escape(stage.Stage)).Append("\"} ")
                .Append(stage.Failures.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    static void AppendHistogramSamples(StringBuilder sb, string name, string labels, HistogramMetrics histogram, double[] bounds)
    {
        long[] buckets = histogram.CumulativeBuckets;
        for (int i = 0; i < bounds.Length; i++)
        {
            long cumulative = i < buckets.Length ? buckets[i] : 0;
            sb.Append(name).Append("_bucket{");
            if (labels.Length > 0)
                sb.Append(labels).Append(',');
            sb.Append("le=\"").Append(bounds[i].ToString("0.###", CultureInfo.InvariantCulture)).Append("\"} ")
                .Append(cumulative.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }

        long inf = buckets.Length > bounds.Length ? buckets[bounds.Length] : (buckets.Length > 0 ? buckets[^1] : 0);
        sb.Append(name).Append("_bucket{");
        if (labels.Length > 0)
            sb.Append(labels).Append(',');
        sb.Append("le=\"+Inf\"} ").Append(inf.ToString(CultureInfo.InvariantCulture)).Append('\n');
        sb.Append(name).Append("_sum");
        AppendBareLabels(sb, labels);
        sb.Append(' ').Append(Num(histogram.Sum)).Append('\n');
        sb.Append(name).Append("_count");
        AppendBareLabels(sb, labels);
        sb.Append(' ').Append(histogram.Count.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    static void AppendBareLabels(StringBuilder sb, string labels)
    {
        if (labels.Length == 0)
            return;
        sb.Append('{').Append(labels).Append('}');
    }

    static void AppendLane(StringBuilder sb, string name, string help, IReadOnlyDictionary<string, long> counts) =>
        AppendLabeledCounter(sb, name, help, "lane", counts);

    static void AppendLabeledCounter(
        StringBuilder sb, string name, string help, string labelName, IReadOnlyDictionary<string, long> counts)
    {
        if (counts.Count == 0)
            return;
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(" counter\n");
        foreach (KeyValuePair<string, long> pair in counts)
        {
            sb.Append(name).Append('{').Append(labelName).Append("=\"").Append(Escape(pair.Key)).Append("\"} ")
                .Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
        }
    }

    static void AppendCounter(StringBuilder sb, string name, string help, long value)
    {
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(" counter\n");
        sb.Append(name).Append(' ').Append(value.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    static void AppendKindGauge(StringBuilder sb, string name, string help, IReadOnlyDictionary<string, int> byKind)
    {
        AppendHelp(sb, name, help);
        sb.Append("# TYPE ").Append(name).Append(" gauge\n");
        foreach (var pair in byKind.OrderBy(p => p.Key, StringComparer.Ordinal))
            sb.Append(name).Append("{kind=\"").Append(pair.Key).Append("\"} ")
                .Append(pair.Value.ToString(CultureInfo.InvariantCulture)).Append('\n');
    }

    static void AppendHelp(StringBuilder sb, string name, string help)
    {
        sb.Append("# HELP ").Append(name).Append(' ').Append(help).Append('\n');
    }

    static bool HasEndpoint(IReadOnlyList<EndpointMetrics> endpoints) => endpoints.Count > 0;

    static string Num(double value)
    {
        if (double.IsNaN(value) || double.IsInfinity(value) || value < 0)
            return "0";
        return value.ToString("0.###", CultureInfo.InvariantCulture);
    }

    static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\n", "\\n", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal);
}

/// <summary>Which families a process exports (#992).</summary>
public enum MetricsRole
{
    Zone,
    Login,
}
