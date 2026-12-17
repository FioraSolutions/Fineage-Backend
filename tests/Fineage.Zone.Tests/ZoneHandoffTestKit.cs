using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>SEC-4 test helper: zone sessions entered in tests must hold a valid account session fence.</summary>
static class ZoneHandoffTestKit
{
    /// <summary>
    /// Pin <c>FINEAGE_ZONE_ID</c> for the test scope so parallel tests cannot desync ticket issue from consume.
    /// </summary>
    public static IDisposable PinZoneId(out string zoneId)
    {
        zoneId = Guid.NewGuid().ToString("N");
        string? prev = Environment.GetEnvironmentVariable(ZoneWorld.SessionOwnerVariable);
        Environment.SetEnvironmentVariable(ZoneWorld.SessionOwnerVariable, zoneId);
        return new PinZoneIdScope(prev);
    }

    public static void ReassertZoneId(string zoneId) =>
        Environment.SetEnvironmentVariable(ZoneWorld.SessionOwnerVariable, zoneId);

    sealed class PinZoneIdScope(string? previous) : IDisposable
    {
        public void Dispose() =>
            Environment.SetEnvironmentVariable(ZoneWorld.SessionOwnerVariable, previous);
    }
    public static void BindSessionWithLease(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        int objectId,
        string account,
        string name,
        int classId,
        int race,
        int sex)
    {
        AccountSessionFence fence = AccountSessionLeaseTestKit.AcquireLease(store, account, objectId, zoneId);
        session.BindAuth(objectId, account, name, classId, fence, race, sex);
    }

    public static void BindSessionWithLease(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        int objectId,
        string account,
        string name,
        int classId)
    {
        BindSessionWithLease(session, store, zoneId, objectId, account, name, classId, 0, 0);
    }

    public static void BindSessionFromHandoff(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        HandoffTicket ticket,
        DateTimeOffset now,
        int race,
        int sex)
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
    }

    public static void BindSessionFromHandoff(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        HandoffTicket ticket,
        DateTimeOffset now)
    {
        BindSessionFromHandoff(session, store, zoneId, ticket, now, 0, 0);
    }

    /// <summary>Issues a new Login→Zone ticket and binds it — required after <see cref="ZoneWorld.LeaveAsync"/> releases the lease.</summary>
    public static void BindSessionFromFreshSelect(
        ZoneSession session,
        IAccountStore store,
        string zoneId,
        string account,
        int characterId,
        DateTimeOffset now,
        int race = 0,
        int sex = 0)
    {
        var handoff = new ZoneTicketStore(store, zoneId);
        var login = new LoginService(store, handoff, WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(() => now));
        var play = login.Select(account, characterId);
        Assert.True(play.Ok && play.Value != null, play.Message);
        BindSessionFromHandoff(session, store, zoneId, play.Value!, now, race, sex);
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
            player.Ticket.Race,
            player.Ticket.Sex);
        return session;
    }
}