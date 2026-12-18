using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Reason-coded inventory validation must refuse before ledger mutation (#1193).
/// </summary>
public sealed class CommandValidationMutationTests
{
    const int Adena = 57;

    [Fact]
    public async Task Destroy_with_excess_count_does_not_mutate_ledger()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        var row = player.Inventory!.Add(Adena, 3);
        string beforeHead = kit.World.LedgerForTests.Head;
        int beforeCount = player.Inventory.CountOf(Adena);

        string? error = await kit.World.TryDestroyItemAsync(session, row.ObjectId, 99, CancellationToken.None);
        Assert.Equal("bad_request", error);
        Assert.Equal(beforeHead, kit.World.LedgerForTests.Head);
        Assert.Equal(beforeCount, player.Inventory.CountOf(Adena));
    }

    [Fact]
    public async Task Destroy_on_foreign_object_id_does_not_mutate_ledger()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync();
        player.Inventory!.Add(Adena, 10);
        string beforeHead = kit.World.LedgerForTests.Head;

        string? error = await kit.World.TryDestroyItemAsync(session, objectId: 9_999_999, count: 1, CancellationToken.None);
        Assert.Equal(InventoryProtocol.NotOwned, error);
        Assert.Equal(beforeHead, kit.World.LedgerForTests.Head);
    }
}