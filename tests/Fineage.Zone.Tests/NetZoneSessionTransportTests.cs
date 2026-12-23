using System.IO;
using Fineage.Accounts;
using Xunit;

namespace Fineage.Zone.Tests;

[Collection(nameof(NetLoopbackWireCollection))]
public sealed class NetZoneSessionTransportTests
{
    [Fact]
    public async Task AuthWithTicketAsync_fails_fast_when_the_server_closes_without_an_auth_result()
    {
        using var deadline = NetTestDeadline.Seconds(30);
        await using var host = await NetZoneHost.StartAsync();
        var session = await host.ConnectAsync();
        await session.HelloAsync(deadline.Token);
        HandoffTicket ticket = session.Ticket("hero", "Hero");
        Task auth = session.AuthWithTicketAsync("hero", ticket.Token, deadline.Token);
        await session.DisconnectAsync();
        await Assert.ThrowsAsync<IOException>(async () => await auth);
        await session.DisposeAsync();
    }
}