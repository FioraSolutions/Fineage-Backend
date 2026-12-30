using Fineage.Accounts;
using Fineage.Testing;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>Mobius petitions: open / cancel / chat via one GM queue (#930).</summary>
public sealed class ZonePetitionTests
{
    static async Task<(ZoneWorld World, ZoneSession Session, ZoneEntity Player)> Enter(
        MemoryAccountStore store, int characterId, string account, string name)
    {
        var world = TestZoneWorld.Own(new ZoneWorld(loadTestCombat: LoadTestCombatSettings.Disabled, expertisePenalty: true, trainerSpLearn: true, accounts: store, ledgerJournal: new MemoryLedgerJournal(), adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.PetitionRequireOnlineGm = false;
        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(session, store, world.SessionOwner, world, characterId, account, name, HumanClasses.Fighter);
        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
        Assert.True(world.TryGetLivePlayer(session, out var player));
        return (world, session, player);
    }

    static (MemoryAccountStore Store, LoginService Login) NewStore()
    {
        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(store, ZoneHandoffTestKit.HandoffStore(store, ZoneHandoffTestKit.AllocateZoneId()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register("petition", "passpass1234").Ok);
        return (store, login);
    }

    [Fact]
    public async Task Open_cancel_and_chat_reach_one_queue()
    {
        var (store, login) = NewStore();
        var a = login.CreateHuman("petition", "Petitioner", HumanClasses.Fighter).Value!;
        var b = login.CreateHuman("petition", "GmHelper", HumanClasses.Fighter).Value!;
        var (world, s1, p1) = await Enter(store, a.Id, "petition", "Petitioner");
        var s2 = new ZoneSession();
        ZoneHandoffTestKit.BindSessionWithLease(s2, store, world.SessionOwner, world, b.Id, "petition", "GmHelper", HumanClasses.Fighter);
        Assert.True(await world.TryEnterAsync(s2, CancellationToken.None));
        Assert.True(world.TryGetLivePlayer(s2, out var gm));

        Assert.Null(await world.TryPetitionAsync(s1, new PetitionRequestMsg
        {
            Content = "Help stuck",
            Type = 1
        }, CancellationToken.None));
        Assert.True(world.Petitions.IsPlayerPending(p1.ObjectId));
        Assert.Equal(1, world.Petitions.PendingCount);
        Assert.True(world.Petitions.TryGet(1, out var entry));
        int id = entry.Id;

        Assert.Null(await world.TryAcceptPetitionAsync(s2, id, CancellationToken.None));
        Assert.True(world.Petitions.IsPlayerInConsultation(p1.ObjectId));
        Assert.True(world.Petitions.IsPlayerInConsultation(gm.ObjectId));

        Assert.Null(await world.TrySayAsync(s1, "stuck near gate", ChatProtocol.PetitionPlayer,
            DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.True(world.Petitions.TryGet(id, out var live));
        Assert.Contains(live.Log, row => row.Text == "stuck near gate");

        Assert.Null(await world.TryPetitionCancelAsync(s2, CancellationToken.None));
        Assert.False(world.Petitions.IsPlayerInConsultation(p1.ObjectId));
    }

    [Fact]
    public async Task Missing_petition_id_on_accept_is_logged_and_ignored()
    {
        var (store, login) = NewStore();
        var a = login.CreateHuman("petition", "GhostGm", HumanClasses.Fighter).Value!;
        var (world, session, _) = await Enter(store, a.Id, "petition", "GhostGm");
        Assert.Null(await world.TryAcceptPetitionAsync(session, petitionId: 9999, CancellationToken.None));
        Assert.Equal(0, world.Petitions.PendingCount);
    }

    [Fact]
    public async Task Petition_say_without_consultation_rejected()
    {
        var (store, login) = NewStore();
        var a = login.CreateHuman("petition", "Lonely", HumanClasses.Fighter).Value!;
        var (world, session, player) = await Enter(store, a.Id, "petition", "Lonely");
        Assert.Null(await world.TrySayAsync(session, "hello?", ChatProtocol.PetitionPlayer,
            DateTimeOffset.UtcNow, CancellationToken.None));
        Assert.False(world.Petitions.IsPlayerInConsultation(player.ObjectId));
    }

    [Fact]
    public async Task Cancel_pending_without_consultation()
    {
        var (store, login) = NewStore();
        var a = login.CreateHuman("petition", "CancelMe", HumanClasses.Fighter).Value!;
        var (world, session, player) = await Enter(store, a.Id, "petition", "CancelMe");
        Assert.Null(await world.TryPetitionAsync(session, new PetitionRequestMsg
        {
            Content = "nvm",
            Type = 2
        }, CancellationToken.None));
        Assert.True(world.Petitions.IsPlayerPending(player.ObjectId));
        Assert.Null(await world.TryPetitionCancelAsync(session, CancellationToken.None));
        Assert.False(world.Petitions.IsPlayerPending(player.ObjectId));
    }
}
