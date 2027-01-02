using Fineage.Zone.DimensionalRift;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class DimensionalRiftActorTests
{
    [Fact]
    public void StartInstance_begins_with_zero_auto_jumps()
    {
        var catalog = DimensionalRiftCatalog.LoadDefault();
        var board = new DimensionalRiftBoard(catalog);
        var actor = new DimensionalRiftActor(board, DimensionalRiftSettings.Default, new Random(1));
        var instance = actor.StartInstance(7, 100, type: 1, room: 1, [100, 101], nowUnixMs: 0);
        Assert.Equal(0, instance.CurrentJumps);
        Assert.False(instance.HasManualJumped);
    }

    [Fact]
    public void Boss_room_extends_auto_jump_delay()
    {
        var catalog = DimensionalRiftCatalog.LoadDefault();
        var settings = new DimensionalRiftSettings { AutoJumpMinSec = 100, AutoJumpMaxSec = 100, BossRoomTimeMultiply = 2f };
        var normal = new DimensionalRiftActor(new DimensionalRiftBoard(catalog), settings, new Random(1))
            .StartInstance(1, 10, 1, 1, [10], 0);
        long normalJump = normal.JumpAtUnixMs;

        var boss = new DimensionalRiftActor(new DimensionalRiftBoard(catalog), settings, new Random(1))
            .StartInstance(2, 20, 1, 9, [20], 0);
        Assert.True(boss.BossRoom);
        Assert.True(boss.JumpAtUnixMs > normalJump);
    }

    [Fact]
    public void Board_blocks_entry_when_only_one_room_left()
    {
        var catalog = DimensionalRiftCatalog.LoadDefault();
        var board = new DimensionalRiftBoard(catalog);
        foreach (int room in board.FreeRooms(1))
        {
            if (room == DimensionalRiftSettings.BossRoomId)
                continue;
            board.Occupy(1, room, room);
        }

        Assert.False(board.IsAllowedEnter(1));
    }
}