using System.Text.Json;
using Fineage.Protocol;
using Xunit;
using Fineage.Accounts;

namespace Fineage.Login.Tests;

public class LoginServiceTests
{
    static LoginService NewService(IAccountStore? store = null, DateTimeOffset? now = null) =>
        new(store ?? MemoryAccountStore.InMemory(), new HandoffTokens(HandoffTestSecrets.Primary), () => now ?? DateTimeOffset.UnixEpoch);

    [Fact]
    public void Play_RegistersHumanFighter_AndIssuesZoneToken()
    {
        var now = DateTimeOffset.UnixEpoch.AddHours(1);
        var service = NewService(now: now);
        var result = service.Play("alice", "secret1", "Aria", HumanClasses.Fighter);

        Assert.True(result.Ok, result.Message);
        var ticket = result.Value!;
        Assert.Equal("alice", ticket.Account);
        Assert.Equal("Aria", ticket.CharacterName);
        Assert.Equal(HumanClasses.Fighter, ticket.ClassId);
        Assert.Equal(HumanClasses.RaceHuman, ticket.Race);
        Assert.Equal(HumanClasses.SexMale, ticket.Sex);
        Assert.Equal(ZoneHandoff.Host, ticket.ZoneHost);
        Assert.Equal(ZoneHandoff.Port, ticket.ZonePort);
        Assert.StartsWith("fa1.", ticket.Token);

        var tokens = new HandoffTokens(HandoffTestSecrets.Primary);
        Assert.True(tokens.TryValidate(ticket.Token, now, out var claims));
        Assert.Equal("Aria", claims.CharacterName);
        Assert.Equal(HumanClasses.Fighter, claims.ClassId);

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
        var result = service.Play("bob", "secret1", "MageOne", HumanClasses.Mystic);
        Assert.True(result.Ok, result.Message);
        Assert.Equal(HumanClasses.Mystic, result.Value!.ClassId);
    }

    [Fact]
    public void Register_RejectsDuplicate_AndBadPassword()
    {
        var service = NewService();
        Assert.True(service.Register("alice", "secret1").Ok);
        var again = service.Register("Alice", "secret1");
        Assert.False(again.Ok);
        Assert.Equal("account_exists", again.Code);

        var login = service.Login("alice", "nope");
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
        var service = new LoginService(store, new HandoffTokens(HandoffTestSecrets.Primary));

        var missing = service.RegisterLanding("NoMail", null, "password123");
        Assert.True(missing.Ok, missing.Message);
        Assert.Equal("nomail", missing.Value);
        Assert.True(service.RegisterLanding("empty_mail", "", "password123").Ok);
        Assert.True(service.RegisterLanding("blank_mail", "   ", "password123").Ok);
        Assert.True(service.RegisterLanding("also_none", null, "password123").Ok);

        var bad = service.RegisterLanding("bad_mail", "not-an-email", "password123");
        Assert.False(bad.Ok);
        Assert.Equal("invalid_email", bad.Code);
        Assert.Equal("invalid_email", service.RegisterLanding("short_mail", "a@b", "password123").Code);
        Assert.Equal("password_matches_username", service.RegisterLanding("longname", null, "longname").Code);

        var withMail = service.RegisterLanding("has_mail", "Has@Example.com", "password123");
        Assert.True(withMail.Ok, withMail.Message);
        Assert.Equal("has_mail", service.Login("HAS_MAIL", "password123").Value);
        Assert.Equal("has_mail", service.Login("has@example.com", "password123").Value);
        Assert.Equal("nomail", service.Login("nomail", "password123").Value);
        Assert.Equal("invalid_credentials", service.Login("missing@example.com", "password123").Code);
        Assert.Equal("email_taken", service.RegisterLanding("other", "has@example.com", "password123").Code);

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
        Assert.True(service.Register("alice", "secret1").Ok);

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
        Assert.True(service.Register("alice", "secret1").Ok);
        Assert.True(service.Register("bob", "secret1").Ok);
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
        var alice = service.Register("alice", "secret1").Value!;
        var bob = service.Register("bob", "secret1").Value!;
        var created = service.CreateHuman(alice, "Aria", HumanClasses.Fighter).Value!;
        Assert.Equal(LobbyProtocol.CharacterNotFound, service.Select(bob, created.Id).Code);
        Assert.True(service.Select(alice, 0, "aria").Ok);
    }

    [Fact]
    public void Handoff_honors_configured_ttl()
    {
        var now = DateTimeOffset.UnixEpoch.AddHours(5);
        var tokens = new HandoffTokens(HandoffTestSecrets.Primary, TimeSpan.FromSeconds(90));
        var service = new LoginService(MemoryAccountStore.InMemory(), tokens, () => now);
        var ticket = service.Play("alice", "secret1", "Aria", HumanClasses.Fighter).Value!;

        Assert.Equal(now.ToUnixTimeSeconds() + 90, ticket.ExpiresUnixSeconds);
        Assert.True(tokens.TryValidate(ticket.Token, now.AddSeconds(89), out _));
        Assert.False(tokens.TryValidate(ticket.Token, now.AddSeconds(90), out _));
    }

    [Fact]
    public void Store_ReloadsAccounts_WithoutPlaintextPassword()
    {
        var tokens = new HandoffTokens(HandoffTestSecrets.Primary);
        var store = MemoryAccountStore.InMemory();
        var service = new LoginService(store, tokens);
        Assert.True(service.Play("alice", "secret1", "Aria", HumanClasses.Fighter).Ok);

        string json = store.ExportSnapshot();
        Assert.DoesNotContain("secret1", json);

        var reloaded = new LoginService(MemoryAccountStore.FromSnapshot(json), tokens);
        Assert.True(reloaded.Login("alice", "secret1").Ok);
        Assert.False(reloaded.Login("alice", "secret2").Ok);
        var listed = reloaded.List("alice");
        Assert.True(listed.Ok);
        Assert.Equal("Aria", listed.Value![0].Name);
    }

    [Fact]
    public async Task CliPlay_PrintsHandoff()
    {
        string? prior = Environment.GetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable);
        var output = new StringWriter();
        var error = new StringWriter();
        int code;
        try
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, HandoffTestSecrets.Primary);
            code = await Cli.RunAsync(
                ["play", "alice", "secret1", "Aria", "mystic"],
                output,
                error,
                MemoryAccountStore.InMemory());
        }
        finally
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, prior);
        }
        Assert.Equal(0, code);
        string text = output.ToString();
        Assert.Contains("HANDOFF", text);
        Assert.Contains("character=Aria", text);
        Assert.Contains("classId=10", text);
        Assert.Contains("zone=127.0.0.1:9777", text);
        Assert.Contains("ZONE_AUTH account=alice password=fa1.", text);
        Assert.DoesNotContain("error", error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    [Trait("Category", "Integration")]
    public async Task Acceptance_RegistersHumanAndReturnsZoneToken()
    {
        string? prior = Environment.GetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, HandoffTestSecrets.Primary);
            await Acceptance_RegistersHumanAndReturnsZoneToken_core();
        }
        finally
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, prior);
        }
    }

    static async Task Acceptance_RegistersHumanAndReturnsZoneToken_core()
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
