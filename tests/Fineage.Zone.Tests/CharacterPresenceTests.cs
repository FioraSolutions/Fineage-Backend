using Fineage.Accounts;
using Fineage.Testing;
using Fineage.Login;
using Fineage.Protocol;
using Fineage.Game.Economy;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

public sealed class CharacterPresenceTests
{
    [Fact]
    public async Task Enter_saves_last_access_and_leave_keeps_the_moved_position()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(store, new ZoneTicketStore(store, zoneId), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        var ticket = login.Play("alice", "secretsecret1", "Aria", HumanClasses.Fighter).Value!;
        var world = TestZoneWorld.Own(new ZoneWorld(
        loadTestCombat: LoadTestCombatSettings.Disabled,
        expertisePenalty: true,
        trainerSpLearn: true,
        accounts: store,
        spawnRandom: new Random(1),
        ledgerJournal: new MemoryLedgerJournal()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session, store, world.SessionOwner, ticket, DateTimeOffset.UtcNow);
        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
        Assert.Contains(new ClassSpawn.Point(session.X, session.Y, session.Z), ClassTemplates.Points(HumanClasses.Fighter));

        int movedX = session.X + 100;
        int movedY = session.Y;
        int movedZ = session.Z;
        Assert.Null(await world.TryMoveAsync(session, movedX, movedY, movedZ, CancellationToken.None));

        await world.LeaveAsync(session, CancellationToken.None);
        ZoneHandoffTestKit.BindSessionFromFreshSelect(
            session, store, world.SessionOwner, ticket.Account, ticket.CharacterId, DateTimeOffset.UtcNow);
        var saved = store.FindById(ticket.Account, ticket.CharacterId);
        Assert.NotNull(saved);
        Assert.True(saved.HasPosition);
        Assert.Equal(movedX, saved.X);
        Assert.Equal(movedY, saved.Y);
        Assert.Equal(movedZ, saved.Z);
        Assert.NotEqual(default, saved.LastAccess);

        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
        Assert.Equal(movedX, session.X);
        Assert.Equal(movedY, session.Y);
        Assert.Equal(movedZ, session.Z);
    }

    [Fact]
    public async Task Enter_while_already_online_stores_the_previous_session_first()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var store = MemoryAccountStore.InMemory();
        Func<DateTimeOffset> now = () => DateTimeOffset.UtcNow;
        var login = new LoginService(
            store,
            new ZoneTicketStore(store, zoneId),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(now));
        var ticket = login.Play("alice", "secretsecret1", "Aria", HumanClasses.Fighter).Value!;
        var world = TestZoneWorld.Own(new ZoneWorld(
        loadTestCombat: LoadTestCombatSettings.Disabled,
        expertisePenalty: true,
        trainerSpLearn: true,
        accounts: store,
        spawnRandom: new Random(2),
        ledgerJournal: new MemoryLedgerJournal()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));

        var first = new ZoneSession();
        var second = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(first, store, world.SessionOwner, ticket, now(), ticket.Race, ticket.Sex);

        Assert.True(await world.TryEnterAsync(first, CancellationToken.None));
        int movedX = first.X + 50;
        Assert.Null(await world.TryMoveAsync(first, movedX, first.Y, first.Z, CancellationToken.None));

        ZoneHandoffTestKit.BindSessionFromFreshSelect(
            second, store, world.SessionOwner, ticket.Account, ticket.CharacterId, now());
        await world.SupersedeAccountSessionAsync(second, second.SessionFence, CancellationToken.None);
        Assert.True(await world.TryEnterAsync(second, CancellationToken.None));
        Assert.False(first.InWorld);
        Assert.True(second.InWorld);
        Assert.Equal(movedX, second.X);
        Assert.Equal(movedX, store.FindById(ticket.Account, ticket.CharacterId)!.X);
    }

    [Fact]
    public async Task Hosted_leave_waits_until_the_snapshot_is_readable()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(store, new ZoneTicketStore(store, zoneId), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        var ticket = login.Play("alice", "secretsecret1", "Aria", HumanClasses.Fighter).Value!;
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            spawnRandom: new Random(3),
            ledgerJournal: new MemoryLedgerJournal()
, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.StartCharacterSnapshotsForTests();
        world.PauseCharacterSnapshotsForTests();
        try
        {
            var session = new ZoneSession();
            ZoneHandoffTestKit.BindSessionFromHandoff(session, store, world.SessionOwner, ticket, DateTimeOffset.UtcNow);
            Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
            int movedX = session.X + 80;
            Assert.Null(await world.TryMoveAsync(session, movedX, session.Y, session.Z, CancellationToken.None));
            Assert.NotEqual(movedX, store.FindById(ticket.Account, ticket.CharacterId)!.X);

            var release = Task.Run(async () =>
            {
                await Task.Delay(100);
                world.ResumeCharacterSnapshotsForTests();
            });
            await world.LeaveAsync(session, CancellationToken.None);
            await release;
            var saved = store.FindById(ticket.Account, ticket.CharacterId);
            Assert.Equal(movedX, saved!.X);
            Assert.NotEqual(default, saved.LastAccess);

            ZoneHandoffTestKit.BindSessionFromFreshSelect(
                session, store, world.SessionOwner, ticket.Account, ticket.CharacterId, DateTimeOffset.UtcNow);
            Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
            Assert.Equal(movedX, session.X);
        }
        finally
        {
            world.ResumeCharacterSnapshotsForTests();
            world.StopCharacterSnapshotsForTests();
        }
    }
}
