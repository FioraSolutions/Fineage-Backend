using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Contract;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Rapid disconnect / reconnect through the real zone handshake must not trip <c>protocol_state</c> when each
/// connection follows Hello → ZoneAuth → EnterWorld order (#1422 reconnect-storm).
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetRapidRelogTests
{
    [Fact]
    public async Task Sequential_rapid_relog_cycles_complete_without_protocol_state()
    {
        await using var host = await NetZoneHost.StartAsync(maxMessagesPerSecond: 240);
        const string account = "relogstorm";
        const string hero = "StormHero";
        SeedAccount(host, account, hero);

        for (int cycle = 0; cycle < 24; cycle++)
        {
            using var timeout = NetTestDeadline.Seconds(120);
            await using var session = await host.ConnectAsync();
            await session.HelloAsync(timeout.Token);
            HandoffTicket ticket = IssuePlayTicket(host, account, hero);
            await session.AuthWithTicketAsync(account, ticket.Token, timeout.Token);
            await session.EnterWorldAsync(timeout.Token);
            Assert.Equal(hero, session.EnteredName);
        }
    }

    [Fact]
    public async Task Superseding_connection_while_the_previous_socket_is_still_open_succeeds()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        const string account = "supersede";
        const string hero = "FirstBody";
        SeedAccount(host, account, hero);

        await using var first = await host.ConnectAsync();
        await first.HelloAsync(timeout.Token);
        await first.AuthWithTicketAsync(account, IssuePlayTicket(host, account, hero).Token, timeout.Token);
        await first.EnterWorldAsync(timeout.Token);
        Assert.True(first.EnteredEntityValue > 0);

        await using var second = await host.ConnectAsync();
        await second.HelloAsync(timeout.Token);
        await second.AuthWithTicketAsync(account, IssuePlayTicket(host, account, hero).Token, timeout.Token);
        await second.EnterWorldAsync(timeout.Token);
        Assert.Equal(hero, second.EnteredName);
        Assert.True(host.IsRegistered((int)second.EnteredEntityValue));
    }

    [Fact]
    public async Task In_world_opcode_before_auth_is_still_protocol_state_rejected()
    {
        using var timeout = NetTestDeadline.Exchange();
        await NetZoneHost.WithSessionAsync(async session =>
        {
            await session.HelloAsync(timeout.Token);
            string code = await session.RefusalCodeAsync(
                NetOpcode.MoveInput,
                NetCodec.EncodeMoveInput(new MoveInputMsg { DestX = 1, DestY = 1, DestZ = 0 }),
                timeout.Token);
            Assert.Equal("protocol_state", code);
        });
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

}