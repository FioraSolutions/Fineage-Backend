using Fineage.Accounts;
using Fineage.Game;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class PreparedItemContainerApplyTests
{
    [Fact]
    public void Apply_rejects_superseded_session_fence_without_mutating_items()
    {
        var store = MemoryAccountStore.InMemory();
        const string account = "fence";
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, "h", "s", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, store.TryAddCharacter(
            account, "Fencer", HumanClasses.Fighter, HumanClasses.RaceHuman, HumanClasses.SexMale, out var created));
        int characterId = created!.Id;
        Assert.True(store.TryReplaceItems(account, characterId, default, [
            new StoredItem(57, 1, EquippedSlot: -1, ObjectId: 100)
        ]));

        AccountSessionFence prepareFence = new(Guid.NewGuid(), 1);
        store.MirrorAccountSessionLease(account, characterId, ZoneIdentity.Resolve(), prepareFence, 0);

        Assert.True(store.TryPrepareReplaceItems(account, characterId, prepareFence, [
            new StoredItem(57, 2, EquippedSlot: -1, ObjectId: 100)
        ], out var prepared));

        AccountSessionFence superseding = new(prepareFence.SessionId, prepareFence.Generation + 1);
        store.MirrorAccountSessionLease(account, characterId, ZoneIdentity.Resolve(), superseding, 0);

        Assert.False(store.TryApplyPreparedItemContainer(
            account, characterId, prepared, MemoryAccountStore.PreparedItemContainerKind.Inventory));

        Assert.Equal(1, store.FindById(account, characterId)!.Items!.Single().Count);
    }
}