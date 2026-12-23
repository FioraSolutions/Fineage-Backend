using Fineage.Zone.Requests;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class PendingRequestBoardTests
{
    [Fact]
    public void TryAdd_blocks_new_ask_while_expired_entry_awaits_expiry_stage_sweep()
    {
        var board = new PendingRequestBoard();
        const int targetObjectId = 100;
        const int firstRequestor = 1;
        const int secondRequestor = 2;
        const long expiredDeadlineMs = 1_000;
        const long nowUnixMs = 2_000;

        Assert.True(board.TryAdd(new PendingTrade(firstRequestor, targetObjectId, "Alice", expiredDeadlineMs)));
        Assert.False(board.Busy(targetObjectId, nowUnixMs));
        Assert.False(board.TryAdd(new PendingTrade(secondRequestor, targetObjectId, "Bob", nowUnixMs + 15_000)));
        Assert.Equal(1, board.Count);
    }
}