using System.Text.Json;
using Fineage.Protocol;
using Xunit;
using Fineage.Accounts;

using Fineage.Net.Host;

using Fineage.Login;
namespace Fineage.Login.Tests;

public class LoginServiceTests
{
    static LoginService NewService(IAccountStore? store = null, DateTimeOffset? now = null)
    {
        store ??= MemoryAccountStore.InMemory();
        return new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(() => now ?? DateTimeOffset.UnixEpoch));
    }

    [Fact]
    public void Play_RegistersHumanFighter_AndIssuesZoneToken()
    {
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        var store = MemoryAccountStore.InMemory();
        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        var service = new LoginService(store, handoff, WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(() => now));
        var result = service.Play("alice", "secretsecret1", "Aria", HumanClasses.Fighter);

        Assert.True(result.Ok, result.Message);
        var ticket = result.Value!;
        Assert.Equal("alice", ticket.Account);
        Assert.Equal("Aria", ticket.CharacterName);
        Assert.Equal(HumanClasses.Fighter, ticket.ClassId);
        Assert.Equal(HumanClasses.RaceHuman, ticket.Race);
        Assert.Equal(HumanClasses.SexMale, ticket.Sex);
        Assert.Equal(ZoneHandoff.AdvertiseHost, ticket.ZoneHost);
        Assert.Equal(ZoneHandoff.AdvertisePort, ticket.ZonePort);
        Assert.DoesNotContain('.', ticket.Token);
        Assert.Equal(ZoneTicketConsumeStatus.Ok, handoff.TryConsume(ticket.Token, "alice", now.AddSeconds(1), out var consumed));
        Assert.Equal(ticket.CharacterId, consumed!.CharacterId);

        var auth = ticket.ToZoneAuth();
        var decoded = Fineage.Net.Contract.NetCodec.DecodeZoneAuth(Fineage.Net.Contract.NetCodec.EncodeZoneAuth(
            new Fineage.Net.Contract.ZoneAuthMsg { Account = auth.Account, Token = auth.Password }));
        Assert.Equal("alice", decoded.Account);
        Assert.Equal(ticket.Token, decoded.Token);
    }

    [Fact]
    public void Play_CreatesHumanMystic()
    {
        var service = NewService();
        var result = service.Play("bob", "secretsecret1", "MageOne", HumanClasses.Mystic);
        Assert.True(result.Ok, result.Message);
        Assert.Equal(HumanClasses.Mystic, result.Value!.ClassId);
    }

    [Fact]
    public void Register_RejectsDuplicate_AndBadPassword()
    {
        var service = NewService();
        Assert.True(service.Register("alice", "secretsecret1").Ok);
        var again = service.Register("Alice", "secretsecret1");
        Assert.False(again.Ok);
        Assert.Equal("account_exists", again.Code);

        var login = service.Login("alice", "nope", LoginCliPeer.Loopback);
        Assert.False(login.Ok);
        Assert.Equal("invalid_credentials", login.Code);

        var shortPw = service.Register("carol", "x");
        Assert.Equal("invalid_password", shortPw.Code);
    }

    [Fact]
    public void RegisterLanding_AllowsMissingEmail_AndRejectsBadEmail()
    {
        Assert.Null(LandingAuth.ValidateEmail(null, out string omitted));
        Assert.Equal("", omitted);
        Assert.Null(LandingAuth.ValidateEmail("", out omitted));
        Assert.Null(LandingAuth.ValidateEmail("   ", out omitted));
        Assert.Equal("", omitted);
        Assert.Equal("invalid_email", LandingAuth.ValidateEmail("not-an-email", out _));
        Assert.Equal("invalid_email", LandingAuth.ValidateEmail("a@b", out _));
        Assert.Null(LandingAuth.ValidateEmail("A@Example.com", out string canonical));
        Assert.Equal("a@example.com", canonical);

        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));

        var missing = service.RegisterLanding("NoMail", null, "securepass123");
        Assert.True(missing.Ok, missing.Message);
        Assert.Equal("nomail", missing.Value);
        Assert.True(service.RegisterLanding("empty_mail", "", "securepass123").Ok);
        Assert.True(service.RegisterLanding("blank_mail", "   ", "securepass123").Ok);
        Assert.True(service.RegisterLanding("also_none", null, "securepass123").Ok);

        var bad = service.RegisterLanding("bad_mail", "not-an-email", "securepass123");
        Assert.False(bad.Ok);
        Assert.Equal("invalid_email", bad.Code);
        Assert.Equal("invalid_email", service.RegisterLanding("short_mail", "a@b", "securepass123").Code);
        Assert.Equal("password_matches_username", service.RegisterLanding("longnameuser", null, "longnameuser").Code);

        var withMail = service.RegisterLanding("has_mail", "Has@Example.com", "securepass123");
        Assert.True(withMail.Ok, withMail.Message);
        Assert.Equal("has_mail", service.Login("HAS_MAIL", "securepass123", LoginCliPeer.Loopback).Value);
        Assert.Equal("has_mail", service.Login("has@example.com", "securepass123", LoginCliPeer.Loopback).Value);
        Assert.Equal("nomail", service.Login("nomail", "securepass123", LoginCliPeer.Loopback).Value);
        Assert.Equal("invalid_credentials", service.Login("missing@example.com", "securepass123", LoginCliPeer.Loopback).Code);
        Assert.Equal("email_taken", service.RegisterLanding("other", "has@example.com", "securepass123").Code);

        using var doc = JsonDocument.Parse(store.ExportSnapshot());
        var byName = doc.RootElement.GetProperty("accounts").EnumerateArray()
            .ToDictionary(account => account.GetProperty("name").GetString()!, account => account);
        Assert.False(byName.ContainsKey("bad_mail"));
        foreach (string name in new[] { "nomail", "empty_mail", "blank_mail", "also_none" })
        {
            Assert.False(HasEmail(byName[name]));
            Assert.DoesNotContain("@", byName[name].GetRawText());
        }

        Assert.Equal("has@example.com", byName["has_mail"].GetProperty("email").GetString());
    }

    static bool HasEmail(JsonElement account) =>
        account.TryGetProperty("email", out var email) &&
        email.ValueKind == JsonValueKind.String &&
        !string.IsNullOrWhiteSpace(email.GetString());

    [Fact]
    public void CreateHuman_RejectsNonHumanNonMaleAndOtherClasses()
    {
        var service = NewService();
        Assert.True(service.Register("alice", "secretsecret1").Ok);

        Assert.Equal(LobbyProtocol.RaceNotSupported, service.CreateHuman("alice", "Elf", HumanClasses.Fighter, race: 1).Code);
        Assert.Equal(LobbyProtocol.SexNotSupported, service.CreateHuman("alice", "Fighter", HumanClasses.Fighter, sex: 2).Code);
        Assert.Equal(LobbyProtocol.RaceNotSupported, service.CreateHuman("alice", "ElfF", classId: 18).Code);
        Assert.Equal(LobbyProtocol.CreationFailed, service.CreateHuman("alice", "War", classId: 1).Code);
        Assert.Equal(LobbyProtocol.InvalidName, service.CreateHuman("alice", "Bad Name", HumanClasses.Fighter).Code);
        Assert.True(service.CreateHuman("alice", "Fighter", HumanClasses.Fighter, sex: HumanClasses.SexFemale).Ok);
    }

    [Fact]
    public void CreateHuman_NamesAreGloballyUnique_AndCappedAtSeven()
    {
        var service = NewService();
        Assert.True(service.Register("alice", "secretsecret1").Ok);
        Assert.True(service.Register("bob", "secretsecret1").Ok);
        Assert.True(service.CreateHuman("alice", "Aria", HumanClasses.Fighter).Ok);
        Assert.Equal("name_taken", service.CreateHuman("bob", "aria", HumanClasses.Mystic).Code);

        for (int i = 0; i < 6; i++)
            Assert.True(service.CreateHuman("alice", "Alt" + i, HumanClasses.Fighter).Ok);
        Assert.Equal("character_limit", service.CreateHuman("alice", "Alt9", HumanClasses.Mystic).Code);
    }

    [Fact]
    public void Select_RequiresOwnership()
    {
        var service = NewService();
        var alice = service.Register("alice", "secretsecret1").Value!;
        var bob = service.Register("bob", "secretsecret1").Value!;
        var created = service.CreateHuman(alice, "Aria", HumanClasses.Fighter).Value!;
        Assert.Equal(LobbyProtocol.CharacterNotFound, service.Select(bob, created.Id).Code);
        Assert.True(service.Select(alice, 0, "aria").Ok);
    }

    [Fact]
    public void Handoff_ttl_is_thirty_seconds()
    {
        var now = DateTimeOffset.UnixEpoch.AddHours(5);
        var store = MemoryAccountStore.InMemory();
        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        var service = new LoginService(store, handoff, WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(() => now));
        var ticket = service.Play("alice", "secretsecret1", "Aria", HumanClasses.Fighter).Value!;

        Assert.Equal(now.ToUnixTimeSeconds() + (long)ZoneTickets.TicketTtl.TotalSeconds, ticket.ExpiresUnixSeconds);
        Assert.Equal(ZoneTicketConsumeStatus.Expired, handoff.TryConsume(ticket.Token, "alice", now.AddSeconds(31), out _));
    }

    [Fact]
    public void Store_ReloadsAccounts_WithoutPlaintextPassword()
    {
        var store = MemoryAccountStore.InMemory();
        var handoff = new ZoneTicketStore(store, ZoneIdentity.Resolve());
        var service = new LoginService(store, handoff, WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Play("alice", "secretsecret1", "Aria", HumanClasses.Fighter).Ok);

        string json = store.ExportSnapshot();
        Assert.DoesNotContain("secretsecret1", json);

        var reloadedStore = MemoryAccountStore.FromSnapshot(json);
        var reloaded = new LoginService(reloadedStore, handoff, WorldStatePunishments.Gate(reloadedStore), LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(reloaded.Login("alice", "secretsecret1", LoginCliPeer.Loopback).Ok);
        Assert.False(reloaded.Login("alice", "secretsecret2", LoginCliPeer.Loopback).Ok);
        var listed = reloaded.List("alice");
        Assert.True(listed.Ok);
        Assert.Equal("Aria", listed.Value![0].Name);
    }

    [Fact]
    public async Task CliPlay_PrintsHandoff()
    {
        var output = new StringWriter();
        var error = new StringWriter();
        int code = await Cli.RunAsync(
            ["play", "alice", "secretsecret1", "Aria", "mystic"],
            output,
            error,
            MemoryAccountStore.InMemory());
        Assert.Equal(0, code);
        string text = output.ToString();
        Assert.Contains("HANDOFF", text);
        Assert.Contains("character=Aria", text);
        Assert.Contains("classId=10", text);
        Assert.Contains("zone=127.0.0.1:9777", text);
        Assert.Contains("ZONE_AUTH account=alice password=", text);
        Assert.DoesNotContain("password=fa1.", text, StringComparison.Ordinal);
        Assert.DoesNotContain("error", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Acceptance_RegistersHumanAndReturnsZoneToken()
    {
        var result = await LoginAcceptance.RunAsync();
        Assert.Equal("HumanOne", result.Fighter.CharacterName);
        Assert.Equal(HumanClasses.Fighter, result.Fighter.ClassId);
        Assert.Equal("selftest", result.Fighter.Account);
        Assert.Equal(HumanClasses.Mystic, result.Mystic.ClassId);
        Assert.Equal("HumanTwo", result.Mystic.CharacterName);
        Assert.Equal(result.Mystic.Token, result.Mystic.ToZoneAuth().Password);
    }
}
