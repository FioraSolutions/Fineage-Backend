using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Punishment;
using Fineage.Login;
using Fineage.Login.Net;
using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class LoginAccountSessionHubTests
{
    [Fact]
    public async Task Second_login_authentication_supersedes_the_first_tcp_session()
    {
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(
            store,
            new ZoneTicketStore(store, "zone-a"),
            WorldStatePunishments.Gate(store),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("dupacct", "passwordpassword1").Ok);
        var server = new NetLoginServer(service, TimeProvider.System);

        await using NetLink first = await NetLink.OpenAsync(server);
        await using NetLink second = await NetLink.OpenAsync(server);
        await first.AutoAuthAsync("dupacct", "passwordpassword1");
        await second.AutoAuthAsync("dupacct", "passwordpassword1");

        await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            await first.ReadAsync();
        });
        Assert.False(second.TransportClosed);

        await second.SendAsync(NetOpcode.ListCharacters, NetCodec.EncodeListCharacters(new()));
        Assert.Equal(NetOpcode.CharacterRoster, (await second.ReadAsync()).Opcode);
    }
}