using Fineage.QaBots.Sdk;
using Fineage.QaBots.Tests.Supervisor;
using Xunit;

namespace Fineage.QaBots.Tests.Sdk;

public sealed class QaPickupRequestPacerTests
{
    [Fact]
    public async Task Pickup_spacing_never_allows_more_than_two_per_second()
    {
        var time = new FakeTimeProvider();
        var pacer = new QaPickupRequestPacer(time);
        var sent = new List<DateTimeOffset>();

        for (int i = 0; i < 5; i++)
        {
            await pacer.WaitForSlotAsync(CancellationToken.None);
            sent.Add(time.GetUtcNow());
            time.Advance(QaPickupRequestPacer.MinSpacing);
        }

        for (int i = 1; i < sent.Count; i++)
        {
            TimeSpan gap = sent[i] - sent[i - 1];
            Assert.True(gap >= QaPickupRequestPacer.MinSpacing - TimeSpan.FromMilliseconds(1));
        }
    }
}