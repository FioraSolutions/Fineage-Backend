using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>SEC-4 test helper: zone sessions entered in tests must hold a valid account session fence.</summary>
static class ZoneHandoffTestKit
{
    /// <summary>Unique zone id for one test world — no process env mutation, safe under parallel xUnit.</summary>
    public static string AllocateZoneId() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// Returns a fresh zone id for the test scope. Does not mutate <c>FINEAGE_ZONE_ID</c>; assign
    /// <see cref="ZoneWorld.SessionOwner"/> explicitly on each world and pass the same id into handoff stores.
    /// </summary>
    public static IDisposable PinZoneId(out string zoneId)
    {
        zoneId = AllocateZoneId();
        return NoopScope.Instance;
    }

    public static ZoneTicketStore HandoffStore(IAccountStore store, ZoneWorld world) =>
        new(store, world.SessionOwner);

    public static ZoneTicketStore HandoffStore(IAccountStore store, string zoneId) =>
        new(store, zoneId);

    /// <summary>Registers a world whose <see cref="ZoneWorld.SessionOwner"/> matches ticket stores built with <paramref name="zoneId"/>.</summary>
    public static ZoneWorld OwnForZone(string zoneId, ZoneWorld world)
    {
        world.SessionOwner = zoneId;
        return TestZoneWorld.Own(world);
    }

    /// <summary>Mirrors production zone auth: <see cref="EntityIdMap.BeginLife"/> on every handoff bind.</summary>
    public static void MirrorZoneAuthBeginLife(ZoneWorld zoneWorld, int objectId)
    {
        zoneWorld.EntityWireGenerations ??= new EntityIdMap();
        zoneWorld.BeginEntityWireLife(objectId);
    }

    /// <summary>No-op: zone ids are passed explicitly per world; nothing is pinned in the process environment.</summary>
    public static void ReassertZoneId(string zoneId) { }

    sealed class NoopScope : IDisposable
    {
        public static readonly NoopScope Instance = new();
        public void Dispose() { }
    }

    public static void BindSessionWithLease(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        ZoneWorld zoneWorld,
        int objectId,
        string account,
        string name,
        int classId,
        int race,
        int sex)
    {
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, account, objectId, zoneId);
        session.BindAuth(objectId, account, name, classId, fence, race, sex);
        MirrorZoneAuthBeginLife(zoneWorld, objectId);
    }

    public static void BindSessionWithLease(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        ZoneWorld zoneWorld,
        int objectId,
        string account,
        string name,
        int classId)
    {
        BindSessionWithLease(session, store, zoneId, zoneWorld, objectId, account, name, classId, 0, 0);
    }

    public static void BindSessionFromHandoff(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        HandoffTicket ticket,
        DateTimeOffset now,
        ZoneWorld zoneWorld,
        int race = 0,
        int sex = 0)
    {
        var handoff = new ZoneTicketStore(store, zoneId);
        Assert.Equal(
            ZoneTicketConsumeStatus.Ok,
            handoff.TryConsume(ticket.Token, ticket.Account, now, out ConsumedZoneTicket? consumed));
        session.BindAuth(
            ticket.CharacterId,
            ticket.Account,
            ticket.CharacterName,
            ticket.ClassId,
            consumed!.SessionFence,
            race,
            sex);
        MirrorZoneAuthBeginLife(zoneWorld, ticket.CharacterId);
    }

    /// <summary>Issues a new Login→Zone ticket and binds it — required after <see cref="ZoneWorld.LeaveAsync"/> releases the lease.</summary>
    public static void BindSessionFromFreshSelect(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        string account,
        int characterId,
        DateTimeOffset now,
        ZoneWorld zoneWorld,
        int race = 0,
        int sex = 0)
    {
        var handoff = new ZoneTicketStore(store, zoneId);
        var login = new LoginService(store, handoff, WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(() => now));
        var play = login.Select(account, characterId);
        Assert.True(play.Ok && play.Value != null, play.Message);
        BindSessionFromHandoff(session, store, zoneId, play.Value!, now, zoneWorld, race, sex);
    }

    public static ZoneSession NewRelogSession(BenchPlayer player, DateTimeOffset now)
    {
        var session = new ZoneSession();
        BindSessionFromFreshSelect(
            session,
            player.Store,
            player.World.SessionOwner,
            player.Ticket.Account,
            player.ObjectId,
            now,
            player.World,
            player.Ticket.Race,
            player.Ticket.Sex);
        return session;
    }
}