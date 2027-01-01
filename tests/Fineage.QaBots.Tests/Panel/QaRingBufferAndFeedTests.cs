using Fineage.QaBots.Panel;
using Fineage.QaBots.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Panel;

public sealed class QaRingBufferAndFeedTests
{
    [Fact]
    public void Ring_buffer_drops_oldest_when_full()
    {
        var ring = new QaRingBuffer<int>(3);
        ring.Add(1);
        ring.Add(2);
        ring.Add(3);
        ring.Add(4);
        Assert.Equal([2, 3, 4], ring.Snapshot());
    }

    [Fact]
    public async Task Repro_sink_records_supervisor_decision()
    {
        var feed = new QaPanelEventFeed();
        var sink = new QaPanelReproSink(feed);
        var doc = new QaSupervisorReproDocument
        {
            DedupKey = "x",
            Classification = "inconclusive",
            Summary = "test",
            Request = new QaSupervisorAnomalyRequest
            {
                RunId = "r",
                Commit = "c",
                Scenario = "s",
                Seed = 1,
                BotId = 0,
                Trigger = new QaSupervisorTrigger("t", "d", DateTimeOffset.UtcNow),
                Snapshot = new QaSupervisorSnapshot(
                    1, 0, 0, 0, 0, 1, 1, 1, 1, 0, false, null, 0, 0),
                HighSignalEvents = [],
                ProtocolTrace = []
            },
            Response = new QaSupervisorResponse
            {
                Classification = "inconclusive",
                Summary = "test",
                Source = "offline"
            },
            HighSignalEvents = [],
            ProtocolTrace = []
        };

        await sink.TryWriteAsync(doc, CancellationToken.None);
        Assert.Single(feed.RecentDecisions());
    }
}