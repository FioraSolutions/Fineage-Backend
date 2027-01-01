using Fineage.QaBots.Reporting;
using Xunit;

namespace Fineage.QaBots.Tests.Reporting;

public sealed class QaPeriodicTelemetryPublisherTests
{
    [Fact]
    public async Task Publishes_immediately_then_on_each_interval_until_cancelled()
    {
        int ticks = 0;
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(250));
        await QaPeriodicTelemetryPublisher.RunAsync(
            _ =>
            {
                ticks++;
                return Task.CompletedTask;
            },
            TimeSpan.FromMilliseconds(50),
            cts.Token);

        Assert.True(ticks >= 2);
    }
}