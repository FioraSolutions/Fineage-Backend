using System.Reflection;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Login;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Testing;
using Fineage.Game.Punishment;
using Fineage.Zone;
using Fineage.Zone.Net;
using Fineage.Zone.Punishment;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>Post-insert session-fence failures must roll back without persisting, tell peers despawn, and close superseded sockets (#1422).</summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetEnterFenceRollbackTests
{
    [Fact]
    public async Task Post_insert_fence_failure_unregisters_skips_persist_fanout_despawn_and_disconnects()
    {
        using var timeout = NetTestDeadline.Exchange();
        var inner = MemoryAccountStore.InMemory();
        var counting = PresenceWriteCountingStore.Wrap(inner);
        await using var host = await StartHostAsync(counting.Proxy, inner);
        var (bridge, rec) = NetBridgeRecorder.Create();
        host.World.NetBridge = bridge;

        const string accountViolator = "fencefail";
        const string accountObserver = "fencewatch";
        const string heroV = "FenceFail";
        const string heroO = "FenceWatch";
        SeedAccount(host, accountViolator, heroV);
        SeedAccount(host, accountObserver, heroO);

        HandoffTicket ticket = IssuePlayTicket(host, accountViolator, heroV);
        int charId = ticket.CharacterId;
        CharacterRecord beforeEnter = counting.Inner.FindById(accountViolator, charId)!;

        await using var observer = await host.ConnectAsync();
        await observer.HelloAsync(timeout.Token);
        await observer.AuthWithTicketAsync(accountObserver, IssuePlayTicket(host, accountObserver, heroO).Token, timeout.Token);
        await observer.EnterWorldAsync(timeout.Token);
        int presenceWritesBeforeViolator = counting.PresenceWrites;

        await using var violator = await host.ConnectAsync();
        await violator.HelloAsync(timeout.Token);
        await violator.AuthWithTicketAsync(accountViolator, ticket.Token, timeout.Token);
        SupersedeLease(host, accountViolator, charId);

        RejectMsg reject = await violator.EnterWorldRejectAsync(timeout.Token);
        Assert.Equal("enter_failed", reject.Code);
        Assert.Equal(ZoneEnterFailure.OwnershipLostClientMessage, reject.Message);

        for (int i = 0; i < 100 && !violator.TransportClosed; i++)
            await Task.Delay(10, timeout.Token);
        Assert.True(violator.TransportClosed);
        for (int i = 0; i < 200 && host.IsRegistered(charId); i++)
            await Task.Delay(10, timeout.Token);
        Assert.False(host.IsRegistered(charId));
        Assert.Equal(presenceWritesBeforeViolator, counting.PresenceWrites);
        CharacterRecord afterFail = counting.Inner.FindById(accountViolator, charId)!;
        Assert.Equal(beforeEnter.X, afterFail.X);
        Assert.Equal(beforeEnter.Y, afterFail.Y);
        Assert.Equal(beforeEnter.Z, afterFail.Z);
        Assert.Equal(beforeEnter.LastAccess, afterFail.LastAccess);

        var despawns = rec.Of(nameof(IWorldEventPublisher.FanoutEntityDespawn));
        Assert.Contains(despawns, d => (int)d[1]! == charId);
        _ = observer;
    }

    [Fact]
    public async Task Post_insert_store_io_exception_rolls_back_and_disconnects()
    {
        using var timeout = NetTestDeadline.Exchange();
        var inner = MemoryAccountStore.InMemory();
        var throwing = ThrowOnLeaseRefreshStore.Wrap(inner);
        await using var host = await StartHostAsync(throwing.Proxy, inner);
        const string account = "ioenter";
        const string hero = "IoHero";
        SeedAccount(host, account, hero);
        HandoffTicket ticket = IssuePlayTicket(host, account, hero);

        await using var session = await host.ConnectAsync();
        await session.HelloAsync(timeout.Token);
        await session.AuthWithTicketAsync(account, ticket.Token, timeout.Token);

        RejectMsg reject = await session.EnterWorldRejectAsync(timeout.Token);
        Assert.Equal("enter_failed", reject.Code);
        Assert.Equal(ZoneEnterFailure.OwnershipLostClientMessage, reject.Message);

        for (int i = 0; i < 100 && !session.TransportClosed; i++)
            await Task.Delay(10, timeout.Token);
        Assert.True(session.TransportClosed);
        for (int i = 0; i < 200 && host.IsRegistered(ticket.CharacterId); i++)
            await Task.Delay(10, timeout.Token);
        Assert.False(host.IsRegistered(ticket.CharacterId));
        Assert.Equal(0, host.World.OnlinePlayerCount);
    }

    [Fact]
    public async Task Disconnect_during_post_insert_fence_enter_still_unregisters_entity()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        const string account = "dropenter";
        const string hero = "DropHero";
        SeedAccount(host, account, hero);
        HandoffTicket ticket = IssuePlayTicket(host, account, hero);

        await using var session = await host.ConnectAsync();
        await session.HelloAsync(timeout.Token);
        await session.AuthWithTicketAsync(account, ticket.Token, timeout.Token);
        SupersedeLease(host, account, ticket.CharacterId);

        await session.SendEnterWorldAsync(timeout.Token);
        await session.DisposeAsync();

        for (int i = 0; i < 200 && host.IsRegistered(ticket.CharacterId); i++)
            await Task.Delay(10, timeout.Token);
        Assert.False(host.IsRegistered(ticket.CharacterId));
        Assert.Equal(0, host.World.OnlinePlayerCount);
    }

    [Fact]
    public async Task RollbackEnterAfterFenceFailureAsync_detaches_live_player()
    {
        using var _zone = ZoneHandoffTestKit.PinZoneId(out string zoneId);
        var store = MemoryAccountStore.InMemory();
        var login = new LoginService(
            store,
            new ZoneTicketStore(store, zoneId),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var ticket = login.Play("rollback", "secretsecret1", "Hero", HumanClasses.Fighter).Value!;
        var world = TestZoneWorld.Own(new ZoneWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: store,
            ledgerJournal: new MemoryLedgerJournal(),
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.SessionOwner = zoneId;

        var session = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromHandoff(session, store, zoneId, ticket, DateTimeOffset.UtcNow, world);
        Assert.True(await world.TryEnterAsync(session, CancellationToken.None));
        SupersedeLease(store, world.SessionOwner, ticket.Account, ticket.CharacterId);

        using var cancelled = new CancellationTokenSource();
        cancelled.Cancel();

        Assert.True(await world.RollbackEnterAfterFenceFailureAsync(session));
        Assert.False(session.InWorld);
        Assert.Equal(0, world.OnlinePlayerCount);
        _ = cancelled;
    }

    [Fact]
    public async Task Superseded_connection_is_disconnected_and_cannot_retry_enter()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        const string account = "supretry";
        const string hero = "BodyOne";
        SeedAccount(host, account, hero);
        HandoffTicket ticket = IssuePlayTicket(host, account, hero);

        await using var first = await host.ConnectAsync();
        await first.HelloAsync(timeout.Token);
        await first.AuthWithTicketAsync(account, ticket.Token, timeout.Token);

        await using var second = await host.ConnectAsync();
        await second.HelloAsync(timeout.Token);
        await second.AuthWithTicketAsync(account, IssuePlayTicket(host, account, hero).Token, timeout.Token);

        RejectMsg firstReject = await first.EnterWorldRejectAsync(timeout.Token);
        Assert.Equal("enter_failed", firstReject.Code);
        for (int i = 0; i < 100 && !first.TransportClosed; i++)
            await Task.Delay(10, timeout.Token);
        Assert.True(first.TransportClosed);

        await second.EnterWorldAsync(timeout.Token);
        Assert.True(host.IsRegistered(ticket.CharacterId));
    }

    [Fact]
    public async Task Retryable_enter_refusal_keeps_move_blocked_then_enter_succeeds()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        const string account = "retryenter";
        const string hero = "RetryHero";
        SeedAccount(host, account, hero);
        HandoffTicket ticket = IssuePlayTicket(host, account, hero);
        long nowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

        await using var session = await host.ConnectAsync();
        await session.HelloAsync(timeout.Token);
        await session.AuthWithTicketAsync(account, ticket.Token, timeout.Token);

        var scheduleBan = new ZoneSession();
        await host.World.OnSimulationAsync(scheduleBan, "test-ban", () =>
        {
            Assert.Null(host.World.PunishmentManager.StartPunishment(
                ticket.CharacterId.ToString(),
                PunishmentAffect.Character,
                PunishmentType.Ban,
                durationMinutes: 0,
                reason: "enter-fence-test",
                punishedBy: "test",
                gmObjectId: 0,
                nowMs));
            return 0;
        }, timeout.Token);

        try
        {
            RejectMsg reject = await session.EnterWorldRejectAsync(timeout.Token);
            Assert.Equal("enter_failed", reject.Code);
            Assert.Equal(ZoneEnterFailure.RetryableClientMessage, reject.Message);

            string moveCode = await session.RefusalCodeAsync(
                NetOpcode.MoveInput,
                NetCodec.EncodeMoveInput(new MoveInputMsg { DestX = 1, DestY = 1, DestZ = 0 }),
                timeout.Token);
            Assert.Equal("protocol_state", moveCode);

            await host.World.OnSimulationAsync(scheduleBan, "test-unban", () =>
            {
                Assert.Null(host.World.PunishmentManager.StopPunishment(
                    ticket.CharacterId.ToString(),
                    PunishmentAffect.Character,
                    PunishmentType.Ban,
                    stoppedBy: "test",
                    gmObjectId: 0));
                Assert.False(host.World.PunishmentManager.IsBanned(
                    account,
                    ticket.CharacterId,
                    DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
                return 0;
            }, timeout.Token);

            await using var retry = await host.ConnectAsync();
            await retry.HelloAsync(timeout.Token);
            await retry.AuthWithTicketAsync(account, IssuePlayTicket(host, account, hero).Token, timeout.Token);
            await retry.EnterWorldAsync(timeout.Token);
            Assert.Equal(hero, retry.EnteredName);
        }
        finally
        {
            host.World.PunishmentManager.StopPunishment(
                ticket.CharacterId.ToString(),
                PunishmentAffect.Character,
                PunishmentType.Ban,
                stoppedBy: "test",
                gmObjectId: 0);
        }
    }

    static async Task<NetZoneHost> StartHostAsync(IAccountStore accounts, MemoryAccountStore inner)
    {
        var world = TestZoneWorld.Own(new ZoneWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: accounts,
            ledgerJournal: new MemoryLedgerJournal(),
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        var handoff = ZoneHandoffTestKit.HandoffStore(accounts, world);
        return await NetZoneHost.StartAsync(world: world, store: inner, handoff: handoff);
    }

    static void SupersedeLease(NetZoneHost host, string account, int characterId) =>
        SupersedeLease(host.Store, host.World.SessionOwner, account, characterId);

    static void SupersedeLease(IAccountStore store, string zoneId, string account, int characterId)
    {
        Assert.Equal(
            AccountSessionLeaseAcquireStatus.Acquired,
            store.TryAcquireAccountSessionLease(
                account,
                characterId,
                zoneId,
                Guid.NewGuid(),
                AccountSessionLeaseCaptureMode.HandoffTicket,
                out _));
    }

    static void SeedAccount(NetZoneHost host, string account, string hero)
    {
        var login = new LoginService(
            host.Store,
            host.Handoff,
            WorldStatePunishments.Gate(host.Store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register(account, "passpass1234").Ok);
        Assert.True(login.CreateHuman(account, hero, HumanClasses.Fighter).Ok);
    }

    static HandoffTicket IssuePlayTicket(NetZoneHost host, string account, string hero)
    {
        var login = new LoginService(
            host.Store,
            host.Handoff,
            WorldStatePunishments.Gate(host.Store),
            LoginServiceDependencies.Create(TimeProvider.System));
        var play = login.Play(account, "passpass1234", hero, HumanClasses.Fighter);
        Assert.True(play.Ok && play.Value != null);
        return play.Value!;
    }

    class PresenceWriteCountingStore : DispatchProxy
    {
        public MemoryAccountStore Inner = null!;
        public int PresenceWrites;
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static PresenceWriteCountingStore Wrap(MemoryAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, PresenceWriteCountingStore>()!;
            var self = (PresenceWriteCountingStore)(object)proxy;
            self.Inner = inner;
            return self;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAccountStore.TrySavePresence))
                PresenceWrites++;
            return targetMethod.Invoke(Inner, args);
        }
    }

    class ThrowOnLeaseRefreshStore : DispatchProxy
    {
        public MemoryAccountStore Inner = null!;
        public Exception LeaseRefreshFault { get; set; } = new IOException("lease refresh IO failure");
        public IAccountStore Proxy => (IAccountStore)(object)this;

        public static ThrowOnLeaseRefreshStore Wrap(MemoryAccountStore inner)
        {
            var proxy = DispatchProxy.Create<IAccountStore, ThrowOnLeaseRefreshStore>()!;
            var self = (ThrowOnLeaseRefreshStore)(object)proxy;
            self.Inner = inner;
            return self;
        }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (targetMethod!.Name == nameof(IAccountStore.TryRefreshAccountSessionLease))
                throw LeaseRefreshFault;
            return targetMethod.Invoke(Inner, args);
        }
    }
}