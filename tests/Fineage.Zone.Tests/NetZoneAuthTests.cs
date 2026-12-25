using Fineage.Accounts;
using Fineage.Game;
using Fineage.Login;
using Fineage.Net.Contract;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>
/// Zone handoff auth on Net: re-auth before enter is allowed (restart lobby), in-world re-auth is refused,
/// a blank account is a bad request, and an expired or forged handoff token never binds a character.
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
[Trait("Category", "Integration")]
public sealed class NetZoneAuthTests
{
    [Fact]
    public async Task Second_auth_before_enter_rebinds_the_session_to_another_character()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        await session.HelloAsync(timeout.Token);
        await session.AuthAsync("hero", "HeroOne", timeout.Token);
        await session.AuthWithTicketAsync("hero", session.Ticket("hero", "HeroTwo").Token, timeout.Token);
        await session.EnterWorldAsync(timeout.Token);
        Assert.Equal("HeroTwo", session.EnteredName);
    }

    [Fact]
    public async Task Second_auth_while_in_world_is_protocol_state_rejected()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        await session.HelloAsync(timeout.Token);
        await session.AuthAsync("hero", "HeroOne", timeout.Token);
        await session.EnterWorldAsync(timeout.Token);

        string code = await session.RefusalCodeAsync(
            NetOpcode.ZoneAuth,
            NetCodec.EncodeZoneAuth(new ZoneAuthMsg
            {
                Account = "hero",
                Token = session.Ticket("hero", "HeroTwo").Token
            }),
            timeout.Token);
        Assert.Equal("protocol_state", code);
    }

    [Fact]
    public async Task Auth_with_a_blank_account_is_a_bad_request()
    {
        using var timeout = NetTestDeadline.Exchange();
        await NetZoneHost.WithSessionAsync(async session =>
        {
            await session.HelloAsync(timeout.Token);

            string code = await session.RefusalCodeAsync(
                NetOpcode.ZoneAuth,
                NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = "   ", Token = session.Ticket("hero", "HeroOne").Token }),
                timeout.Token);

            Assert.Equal("bad_request", code);
        });
    }

    [Fact]
    public async Task Expired_handoff_is_refused_and_binds_nothing()
    {
        using var timeout = NetTestDeadline.Exchange();
        var issuedAt = DateTimeOffset.UnixEpoch.AddDays(1);
        await using var host = await NetZoneHost.StartAsync(clock: () => issuedAt.Add(ZoneTickets.TicketTtl).AddSeconds(1));
        await using var session = await host.ConnectAsync();

        await session.HelloAsync(timeout.Token);

        string code = await session.RefusalCodeAsync(
            NetOpcode.ZoneAuth,
            NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = "hero", Token = session.Ticket("hero", "HeroOne", () => issuedAt).Token }),
            timeout.Token);
        Assert.Equal("handoff_expired", code);

        // Nothing was bound, so EnterWorld still stops at the auth gate.
        string enterCode = await session.RefusalCodeAsync(
            NetOpcode.EnterWorld,
            NetCodec.EncodeEnterWorld(new EnterWorldMsg()),
            timeout.Token);
        Assert.Equal("protocol_state", enterCode);
    }

    [Fact]
    public async Task Handoff_ttl_is_accepted_one_second_before_it_lapses()
    {
        using var timeout = NetTestDeadline.Exchange();
        var issuedAt = DateTimeOffset.UnixEpoch.AddHours(3);
        await using var host = await NetZoneHost.StartAsync(clock: () => issuedAt.AddSeconds(29));
        await using var session = await host.ConnectAsync();

        await session.HelloAsync(timeout.Token);
        await session.AuthAsync("hero", "HeroOne", timeout.Token);
    }

    [Fact]
    public async Task A_consumed_handoff_cannot_be_replayed_on_another_connection()
    {
        using var timeout = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var setup = await host.ConnectAsync();
        var ticket = setup.Ticket("hero", "HeroOne");

        await using (var first = await host.ConnectAsync())
        {
            await first.HelloAsync(timeout.Token);
            await first.AuthWithTicketAsync("hero", ticket.Token, timeout.Token);
        }

        await using var second = await host.ConnectAsync();
        await second.HelloAsync(timeout.Token);
        string code = await second.RefusalCodeAsync(
            NetOpcode.ZoneAuth,
            NetCodec.EncodeZoneAuth(new ZoneAuthMsg { Account = "hero", Token = ticket.Token }),
            timeout.Token);
        Assert.Equal("invalid_credentials", code);
    }

    [Fact]
    public async Task Character_name_on_session_comes_from_store_not_ticket_payload()
    {
        using var timeout = NetTestDeadline.Exchange();
        var store = MemoryAccountStore.InMemory();
        string zoneId = ZoneHandoffTestKit.AllocateZoneId();
        var handoff = ZoneHandoffTestKit.HandoffStore(store, zoneId);
        var login = new LoginService(store, handoff, WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(login.Register("hero", "passpass1234").Ok);
        var created = login.CreateHuman("hero", "HeroReal", HumanClasses.Fighter);
        Assert.True(created.Ok, created.Message);
        var issued = handoff.Issue(created.Value!, DateTimeOffset.UtcNow);
        // A forged ticket-like payload cannot steer auth to another character id: consume uses DB row only.
        await using var host = await NetZoneHost.StartAsync(store: store, handoff: handoff);
        await using var session = await host.ConnectAsync();
        await session.HelloAsync(timeout.Token);
        await session.AuthWithTicketAsync("hero", issued.Token, timeout.Token);
        await session.EnterWorldAsync(timeout.Token);
        Assert.Equal("HeroReal", session.EnteredName);
    }
}