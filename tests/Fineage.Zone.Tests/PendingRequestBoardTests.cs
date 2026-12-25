using Fineage.Zone.Requests;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class PendingRequestBoardTests
{
    [Fact]
    public void TryAdd_replaces_expired_target_entry_before_expiry_stage_runs()
    {
        var board = new PendingRequestBoard();
        const int targetObjectId = 100;
        const int firstRequestor = 1;
        const int secondRequestor = 2;
        const long expiredDeadlineMs = 1_000;
        const long nowUnixMs = 2_000;

        Assert.True(board.TryAdd(new PendingTrade(firstRequestor, targetObjectId, "Alice", expiredDeadlineMs), nowUnixMs));
        Assert.False(board.Busy(targetObjectId, nowUnixMs));
        Assert.True(board.TryAdd(new PendingTrade(secondRequestor, targetObjectId, "Bob", nowUnixMs + 15_000), nowUnixMs));
        Assert.Equal(1, board.Count);
        Assert.True(board.TryReceive(targetObjectId, out PendingTrade? live));
        Assert.Equal(secondRequestor, live!.RequestorObjectId);
    }

    [Fact]
    public void TryAdd_refuses_when_target_still_has_active_ask()
    {
        var board = new PendingRequestBoard();
        const int targetObjectId = 100;
        long now = 10_000;
        long activeExpiry = now + 15_000;

        Assert.True(board.TryAdd(new PendingTrade(1, targetObjectId, "Alice", activeExpiry), now));
        Assert.True(board.Busy(targetObjectId, now));
        Assert.False(board.TryAdd(new PendingTrade(2, targetObjectId, "Bob", activeExpiry), now));
    }
}