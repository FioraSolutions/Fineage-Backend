using Fineage.Accounts;
using Fineage.Testing;
using Xunit;
using LobbyProtocol = Fineage.Protocol.LobbyProtocol;

namespace Fineage.Login.Tests;

/// <summary>
/// A character in a live session is not deletable. Mobius deletes a character from the character selection screen
/// (<c>GameClient.deleteCharByObjId</c>), i.e. only while it is offline; removing one that a zone still holds would let
/// the session keep writing rows the delete just removed.
/// <para>
/// The refusal is decided inside the delete transaction (<see cref="IAccountStore.TryHardDelete"/> reads the lease and
/// locks the row), so the answer cannot race the session. The login service reports a delete reason of its own, so the
/// player sees "still in the world" instead of a generic failure.
/// </para>
/// </summary>
public sealed class CharacterDeleteWhileOnlineTests
{
    static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-01-01T00:00:00Z");

    [Fact]
    public void Deleting_a_character_in_a_live_session_is_refused_with_its_own_reason()
    {
        var (service, store, account, id) = Create();

        // The zone holds the character: the delete would remove rows under a live session.
        AccountSessionLeaseTestKit.AcquireLease(store, account, id);

        var refused = service.Delete(account, characterId: id);
        Assert.False(refused.Ok);
        Assert.Equal(LobbyProtocol.CharacterOnline, refused.Code);
        Assert.NotNull(store.FindById(account, id));
        Assert.Empty(store.ListCharacterDeletedEvents());
    }

    [Fact]
    public void The_same_character_is_deletable_once_its_session_ended()
    {
        var (service, store, account, id) = Create();
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, account, id);
        Assert.False(service.Delete(account, characterId: id).Ok);

        Assert.True(store.TryReleaseAccountSessionLease(account, id, fence));

        var deleted = service.Delete(account, characterId: id);
        Assert.True(deleted.Ok, deleted.Message);
        Assert.Null(store.FindById(account, id));
        // The delete left its outbox event for the zone, which is the only ledger writer.
        Assert.Single(store.ListCharacterDeletedEvents());
    }

    [Fact]
    public void A_stale_lease_does_not_block_the_delete()
    {
        var (service, store, account, id) = Create();
        DateTimeOffset claimedAt = Now;
        store.Clock = () => claimedAt;
        AccountSessionLeaseTestKit.AcquireLease(store, account, id);

        // The zone died without releasing it: the lease is past its length and a delete is allowed again.
        store.Clock = () => claimedAt.AddMilliseconds(CharacterSessionLease.LengthMs);
        Assert.False(store.IsCharacterInSession(id));

        var deleted = service.Delete(account, characterId: id);
        Assert.True(deleted.Ok, deleted.Message);
    }

    static (LoginService Service, MemoryAccountStore Store, string Account, int CharacterId) Create()
    {
        var store = MemoryAccountStore.InMemory();
        // One clock for the delete timer and the session lease, so the test's time is the store's time.
        store.Clock = () => Now;
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, ZoneIdentity.Resolve()),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(() => Now),
            deleteAfterDays: 0);
        const string account = "online";
        Assert.True(service.Register(account, "passpass1234").Ok);
        var created = service.CreateHuman(account, "Online", HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        int id = store.List(account).Single().Id;
        return (service, store, account, id);
    }
}
