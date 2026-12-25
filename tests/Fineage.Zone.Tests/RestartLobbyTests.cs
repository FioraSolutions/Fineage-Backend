using Fineage.Accounts;
using Fineage.Game.Economy;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// RequestRestart persists the character, keeps the account on the connection, and sends the lobby roster.
/// </summary>
[Collection(nameof(NetLoopbackWireCollection))]
public sealed class RestartLobbyTests
{
    [Fact]
    public void Restart_response_roundtrips()
    {
        var bytes = NetCodec.EncodeRestartResponse(new RestartResponseMsg { Ok = false, Code = RestartProtocol.Combat });
        var decoded = NetCodec.DecodeRestartResponse(bytes);
        Assert.False(decoded.Ok);
        Assert.Equal(RestartProtocol.Combat, decoded.Code);
    }

    [Fact]
    public void Empty_roster_is_logged_for_the_account()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var session = new ZoneSession();
        session.NoteForLog("lobby-empty");

        Assert.Empty(kit.World.RosterAfterRestart(session));
    }

    [Fact]
    public async Task Restart_persists_before_the_roster_and_keeps_the_account()
    {
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        using var ct = NetTestDeadline.Exchange();
        await session.HelloAsync(ct.Token);
        await session.AuthAsync("restart1", "Hero", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        int id = new EntityId(session.EnteredEntityValue, 1).ToObjectId();
        host.World.RunOnWorldThread(() =>
        {
            Assert.True(host.World.TryGetLivePlayerById(id, out var player));
            player.X = 11111;
            player.Y = 22222;
            player.Z = -3333;
        });

        await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        var response = NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload);
        Assert.True(response.Ok);
        var roster = NetCodec.DecodeCharacterRoster((await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token)).Payload);
        var row = Assert.Single(roster.Characters, c => c.Name == "Hero");
        Assert.Equal(11111, row.X);
        Assert.Equal(22222, row.Y);
        Assert.Equal(-3333, row.Z);

        Assert.Equal(0, host.World.OnlinePlayerCount);
        var stored = host.Store.FindById("restart1", id);
        Assert.NotNull(stored);
        Assert.Equal(11111, stored!.X);
        Assert.Equal(22222, stored.Y);
        Assert.Equal(-3333, stored.Z);

        await session.AuthAsync("restart1", "Hero", ct.Token);
    }

    [Fact]
    public async Task Combat_refuses_restart_and_leaves_the_player_in_the_world()
    {
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        using var ct = NetTestDeadline.Exchange();
        await session.HelloAsync(ct.Token);
        await session.AuthAsync("restart2", "Fighter", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        int id = new EntityId(session.EnteredEntityValue, 1).ToObjectId();
        host.World.RunOnWorldThread(() =>
        {
            Assert.True(host.World.TryGetLivePlayerById(id, out var player));
            player.CombatUntilUnixMs = long.MaxValue;
        });

        await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        var response = NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload);
        Assert.False(response.Ok);
        Assert.Equal(RestartProtocol.Combat, response.Code);
        Assert.Equal(1, host.World.OnlinePlayerCount);
        Assert.True(host.World.RunOnWorldThread(() => host.World.TryGetLivePlayerById(id, out _)));

        int startX;
        int startY;
        int startZ;
        (startX, startY, startZ) = host.World.RunOnWorldThread(() =>
        {
            Assert.True(host.World.TryGetLivePlayerById(id, out var player));
            return (player.X, player.Y, player.Z);
        });
        await session.SendAsync(
            NetOpcode.MoveInput,
            NetCodec.EncodeMoveInput(new MoveInputMsg { DestX = startX + 30, DestY = startY, DestZ = startZ }),
            ct.Token);
        int movedX = startX;
        for (int step = 0; step < 40 && movedX == startX; step++)
        {
            host.World.StepSimulation();
            movedX = host.World.RunOnWorldThread(() =>
            {
                Assert.True(host.World.TryGetLivePlayerById(id, out var player));
                return player.X;
            });
        }

        Assert.NotEqual(startX, movedX);

        await session.DisconnectAsync();
        Assert.Equal(0, host.World.OnlinePlayerCount);
        Assert.False(host.IsRegistered(id));
        Assert.False(host.World.RunOnWorldThread(() => host.World.TryGetLivePlayerById(id, out _)));
    }

    [Fact]
    public void Restart_save_failed_code_roundtrips()
    {
        var bytes = NetCodec.EncodeRestartResponse(new RestartResponseMsg { Ok = false, Code = RestartProtocol.SaveFailed });
        var decoded = NetCodec.DecodeRestartResponse(bytes);
        Assert.False(decoded.Ok);
        Assert.Equal(RestartProtocol.SaveFailed, decoded.Code);
    }

    [Theory]
    [InlineData(NetOpcode.ListCharacters)]
    [InlineData(NetOpcode.SelectCharacter)]
    [InlineData(NetOpcode.CreateCharacter)]
    [InlineData(NetOpcode.DeleteCharacter)]
    [InlineData(NetOpcode.RestoreCharacter)]
    public async Task Lobby_opcodes_are_rejected_before_zone_auth(ushort opcode)
    {
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        using var ct = NetTestDeadline.Exchange();
        await session.HelloAsync(ct.Token);

        byte[] payload = opcode switch
        {
            NetOpcode.SelectCharacter => NetCodec.EncodeSelectCharacter(new Fineage.Net.Contract.SelectCharacterMsg { CharacterId = 1 }),
            NetOpcode.CreateCharacter => NetCodec.EncodeCreateCharacter(new Fineage.Net.Contract.CreateCharacterMsg { Name = "Alt", ClassId = HumanClasses.Fighter }),
            NetOpcode.DeleteCharacter => NetCodec.EncodeDeleteCharacter(new Fineage.Net.Contract.DeleteCharacterMsg { CharacterId = 1 }),
            NetOpcode.RestoreCharacter => NetCodec.EncodeRestoreCharacter(new Fineage.Net.Contract.RestoreCharacterMsg { CharacterId = 1 }),
            _ => []
        };

        var reply = await session.ExchangeAsync(opcode, payload, ct.Token);
        Assert.Equal(NetOpcode.Reject, reply.Opcode);
        Assert.Equal("protocol_state", NetCodec.DecodeReject(reply.Payload).Code);
    }

    [Fact]
    public async Task Post_restart_lobby_lists_creates_selects_and_zone_auth()
    {
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        using var ct = NetTestDeadline.Exchange();
        await session.HelloAsync(ct.Token);
        await session.AuthAsync("lobby1", "Hero", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        Assert.True(NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload).Ok);
        await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

        await session.SendAsync(NetOpcode.ListCharacters, [], ct.Token);
        var roster = NetCodec.DecodeCharacterRoster((await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token)).Payload);
        Assert.Contains(roster.Characters, c => c.Name == "Hero");

        var create = NetCodec.EncodeCreateCharacter(new Fineage.Net.Contract.CreateCharacterMsg
        {
            Name = "AltOne",
            ClassId = HumanClasses.Fighter,
            Race = HumanClasses.RaceHuman,
            Sex = HumanClasses.SexMale
        });
        await session.SendAsync(NetOpcode.CreateCharacter, create, ct.Token);
        Assert.True(NetCodec.DecodeCreateResult((await session.ExpectAsync(NetOpcode.CreateResult, ct.Token)).Payload).Ok);
        await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

        int altId = host.Store.FindByName("lobby1", "AltOne")!.Id;
        var select = NetCodec.EncodeSelectCharacter(new Fineage.Net.Contract.SelectCharacterMsg { CharacterId = altId });
        var handoff = await session.ExchangeAsync(NetOpcode.SelectCharacter, select, ct.Token);
        Assert.Equal(NetOpcode.Handoff, handoff.Opcode);
        var ticket = NetCodec.DecodeHandoff(handoff.Payload);
        Assert.Equal("lobby1", ticket.Account);
        Assert.Equal(altId, ticket.CharacterId);

        await session.AuthWithTicketAsync("lobby1", ticket.Token, ct.Token);
        await session.EnterWorldAsync(ct.Token);
        Assert.Equal("AltOne", session.EnteredName);
        Assert.Equal(1, host.World.OnlinePlayerCount);
    }

    [Fact]
    public async Task Zone_post_restart_create_journals_starter_kit_on_first_enter()
    {
        var journal = new MemoryLedgerJournal();
        var inner = MemoryAccountStore.InMemory();
        var world = TestZoneWorld.Own(new ZoneWorld(
            LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            accounts: inner,
            ledgerJournal: journal,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        await using var host = await NetZoneHost.StartAsync(world: world, store: inner);
        await using var session = await host.ConnectAsync();
        using var ct = NetTestDeadline.Exchange();
        await session.HelloAsync(ct.Token);
        await session.AuthAsync("ledger1", "Hero", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        Assert.True(NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload).Ok);
        await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

        var create = NetCodec.EncodeCreateCharacter(new Fineage.Net.Contract.CreateCharacterMsg
        {
            Name = "LedgerAlt",
            ClassId = HumanClasses.Fighter,
            Race = HumanClasses.RaceHuman,
            Sex = HumanClasses.SexMale
        });
        await session.SendAsync(NetOpcode.CreateCharacter, create, ct.Token);
        Assert.True(NetCodec.DecodeCreateResult((await session.ExpectAsync(NetOpcode.CreateResult, ct.Token)).Payload).Ok);
        await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

        int altId = inner.FindByName("ledger1", "LedgerAlt")!.Id;
        Assert.DoesNotContain(journal.Entries, e => e.Transaction.Kind == LedgerTxKind.StarterKit && e.Transaction.CausedBy == altId);

        await session.SendAsync(NetOpcode.SelectCharacter, NetCodec.EncodeSelectCharacter(new Fineage.Net.Contract.SelectCharacterMsg { CharacterId = altId }), ct.Token);
        var handoff = await session.ExpectAsync(NetOpcode.Handoff, ct.Token);
        var ticket = NetCodec.DecodeHandoff(handoff.Payload);
        await session.AuthWithTicketAsync("ledger1", ticket.Token, ct.Token);
        await session.EnterWorldAsync(ct.Token);
        var entry = Assert.Single(journal.Entries, e => e.Transaction.Kind == LedgerTxKind.StarterKit && e.Transaction.CausedBy == altId);
        Assert.Equal(altId, entry.Transaction.CausedBy);
    }

    [Fact]
    public async Task Post_restart_delete_and_restore_round_trip()
    {
        string? priorDeleteDays = Environment.GetEnvironmentVariable("FINEAGE_DELETE_CHAR_AFTER_DAYS");
        Environment.SetEnvironmentVariable("FINEAGE_DELETE_CHAR_AFTER_DAYS", "7");
        try
        {
            await using var host = await NetZoneHost.StartAsync();
            await using var session = await host.ConnectAsync();
            using var ct = NetTestDeadline.Exchange();
            await session.HelloAsync(ct.Token);
            await session.AuthAsync("lobbyDel", "Played", ct.Token);
            await session.EnterWorldAsync(ct.Token);

            await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
            Assert.True(NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload).Ok);
            await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

            var create = NetCodec.EncodeCreateCharacter(new Fineage.Net.Contract.CreateCharacterMsg
            {
                Name = "DeleteMe",
                ClassId = HumanClasses.Fighter,
                Race = HumanClasses.RaceHuman,
                Sex = HumanClasses.SexMale
            });
            await session.SendAsync(NetOpcode.CreateCharacter, create, ct.Token);
            Assert.True(NetCodec.DecodeCreateResult((await session.ExpectAsync(NetOpcode.CreateResult, ct.Token)).Payload).Ok);
            await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

            int deleteId = host.Store.FindByName("lobbyDel", "DeleteMe")!.Id;
            var delete = NetCodec.EncodeDeleteCharacter(new Fineage.Net.Contract.DeleteCharacterMsg { CharacterId = deleteId });
            await session.SendAsync(NetOpcode.DeleteCharacter, delete, ct.Token);
            var deleteResult = NetCodec.DecodeDeleteResult((await session.ExpectAsync(NetOpcode.DeleteResult, ct.Token)).Payload);
            Assert.True(deleteResult.Ok);
            Assert.Equal(deleteId, deleteResult.CharacterId);
            var roster = NetCodec.DecodeCharacterRoster((await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token)).Payload);
            Assert.Contains(roster.Characters, c => c.CharacterId == deleteId && c.PendingDelete);

            var restore = NetCodec.EncodeRestoreCharacter(new Fineage.Net.Contract.RestoreCharacterMsg { CharacterId = deleteId });
            await session.SendAsync(NetOpcode.RestoreCharacter, restore, ct.Token);
            var restoreResult = NetCodec.DecodeDeleteResult((await session.ExpectAsync(NetOpcode.DeleteResult, ct.Token)).Payload);
            Assert.True(restoreResult.Ok);
            Assert.Equal(deleteId, restoreResult.CharacterId);
            roster = NetCodec.DecodeCharacterRoster((await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token)).Payload);
            Assert.Contains(roster.Characters, c => c.CharacterId == deleteId && !c.PendingDelete);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FINEAGE_DELETE_CHAR_AFTER_DAYS", priorDeleteDays);
        }
    }

    [Fact]
    public async Task Repeat_select_character_after_abandoned_handoff_stays_on_socket()
    {
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        using var ct = NetTestDeadline.Exchange();
        await session.HelloAsync(ct.Token);
        await session.AuthAsync("lobby2", "PickMe", ct.Token);
        await session.EnterWorldAsync(ct.Token);

        await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        Assert.True(NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload).Ok);
        await session.ExpectAsync(NetOpcode.CharacterRoster, ct.Token);

        int id = host.Store.FindByName("lobby2", "PickMe")!.Id;
        var select = NetCodec.EncodeSelectCharacter(new Fineage.Net.Contract.SelectCharacterMsg { CharacterId = id });
        var first = await session.ExchangeAsync(NetOpcode.SelectCharacter, select, ct.Token);
        Assert.Equal(NetOpcode.Handoff, first.Opcode);
        var firstTicket = NetCodec.DecodeHandoff(first.Payload);

        // Abandon the ticket: issue another select on the same connection instead of EnterWorld.
        var second = await session.ExchangeAsync(NetOpcode.SelectCharacter, select, ct.Token);
        Assert.Equal(NetOpcode.Handoff, second.Opcode);
        var ticket = NetCodec.DecodeHandoff(second.Payload);
        Assert.NotEqual(firstTicket.Token, ticket.Token);
        Assert.Equal(ZoneTicketConsumeStatus.Ok, host.Handoff.TryConsume(ticket.Token, ticket.Account, DateTimeOffset.UtcNow, out _));
        // Until consumed, an abandoned ticket remains valid; the client should auth with the latest handoff.
        Assert.Equal(ZoneTicketConsumeStatus.Ok, host.Handoff.TryConsume(firstTicket.Token, firstTicket.Account, DateTimeOffset.UtcNow, out _));
    }

    [Fact]
    public async Task Failed_restart_still_sends_EntityDespawn_to_watcher()
    {
        using var ct = NetTestDeadline.Exchange();
        await using var host = await NetZoneHost.StartAsync();
        await using var leaver = await host.ConnectAsync();
        await using var watcher = await host.ConnectAsync();

        await leaver.HelloAsync(ct.Token);
        await leaver.AuthAsync("savea", "HumanOne", ct.Token);
        await leaver.EnterWorldAsync(ct.Token);

        await watcher.HelloAsync(ct.Token);
        await watcher.AuthAsync("saveb", "HumanTwo", ct.Token);
        await watcher.EnterWorldAsync(ct.Token);
        Assert.Equal(2, host.World.OnlinePlayerCount);

        ulong leaverEntity = leaver.EnteredEntityValue;
        host.World.FailNextLogoutFlush = true;
        await leaver.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        var response = NetCodec.DecodeRestartResponse((await leaver.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload);
        Assert.False(response.Ok);
        Assert.Equal(RestartProtocol.SaveFailed, response.Code);

        var despawn = await watcher.ExpectAsync(NetOpcode.EntityDespawn, ct.Token);
        Assert.Equal(leaverEntity, NetCodec.DecodeEntityDespawn(despawn.Payload).EntityValue);
        Assert.Equal(1, host.World.OnlinePlayerCount);
    }

    [Fact]
    public async Task Restart_save_failure_does_not_reply_ok()
    {
        await using var host = await NetZoneHost.StartAsync();
        await using var session = await host.ConnectAsync();
        using var ct = NetTestDeadline.Exchange();
        await session.HelloAsync(ct.Token);
        await session.AuthAsync("lobby3", "Saver", ct.Token);
        await session.EnterWorldAsync(ct.Token);
        int id = new EntityId(session.EnteredEntityValue, 1).ToObjectId();

        host.World.FailNextLogoutFlush = true;
        await session.SendAsync(NetOpcode.RequestRestart, [], ct.Token);
        var response = NetCodec.DecodeRestartResponse((await session.ExpectAsync(NetOpcode.RestartResponse, ct.Token)).Payload);
        Assert.False(response.Ok);
        Assert.Equal(RestartProtocol.SaveFailed, response.Code);
        Assert.Equal(0, host.World.OnlinePlayerCount);
        Assert.False(host.IsRegistered(id));
        Assert.False(host.Store.TryGetActiveSessionFence("lobby3", id, out _));

        await using var relog = await host.ConnectAsync();
        await relog.HelloAsync(ct.Token);
        await relog.AuthAsync("lobby3", "Saver", ct.Token);
        await relog.EnterWorldAsync(ct.Token);
    }
}
