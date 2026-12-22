using System.Diagnostics;
using System.Net;
using System.Security.Cryptography;
using Fineage.Accounts;
using Fineage.Game.Punishment;
using Fineage.Net.Host;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-8 (#1313) password hashing, PHC, dummy KDF path, rehash-on-login, unified policy.</summary>
public sealed class Sec8PasswordHashingTests
{
    static readonly IPEndPoint Peer = new(IPAddress.Loopback, 0);
    const string RegisterPassword = "registerpass1";
    const string LegacyPassword = "legacy9chars";

    static LoginService NewService(MemoryAccountStore store) =>
        new(store, new ZoneTicketStore(store, ZoneIdentity.Resolve()), WorldStatePunishments.Gate(store), LoginServiceDependencies.Create(TimeProvider.System));

    [Fact]
    public void PasswordHasher_PhcRoundtrip_AndNeedsRehash()
    {
        var (hash, salt, iterations) = PasswordHasher.Hash(RegisterPassword);
        Assert.Equal(0, iterations);
        Assert.Equal("", salt);
        Assert.True(PasswordHasher.IsPhcCredential(hash));
        Assert.True(PasswordHasher.Verify(RegisterPassword, hash, salt, iterations));
        Assert.False(PasswordHasher.NeedsRehash(hash, salt, iterations));
    }

    [Fact]
    public void PasswordHasher_LegacyRoundtrip_NeedsRehash()
    {
        byte[] saltBytes = RandomNumberGenerator.GetBytes(16);
        int legacyIterations = 10_000;
        byte[] digest = Rfc2898DeriveBytes.Pbkdf2(LegacyPassword, saltBytes, legacyIterations, HashAlgorithmName.SHA256, 32);
        string hash = Convert.ToBase64String(digest);
        string salt = Convert.ToBase64String(saltBytes);
        Assert.True(PasswordHasher.Verify(LegacyPassword, hash, salt, legacyIterations));
        Assert.True(PasswordHasher.NeedsRehash(hash, salt, legacyIterations));
    }

    [Fact]
    public void PasswordHasher_OutOfBoundsPhcParameters_RejectWithoutRunningKdf()
    {
        string malicious = "$pbkdf2-sha256$v=1$i=900000,l=32$AQIDBAUGBwgJCgsMDQ4PEA$nOnDJzliRIHcUWlDhXjECIwe78Ee5rmfSElYx2ZMeUA";
        long elapsed = TimeKdf(() => PasswordHasher.Verify("any", malicious, "", 0));
        Assert.False(PasswordHasher.Verify("any", malicious, "", 0));
        Assert.InRange(elapsed, 0, 25);
    }

    [Fact]
    public void PasswordHasher_OutOfBoundsLegacyIterations_RejectWithoutRunningKdf()
    {
        byte[] saltBytes = RandomNumberGenerator.GetBytes(16);
        string hash = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        string salt = Convert.ToBase64String(saltBytes);
        long elapsed = TimeKdf(() => PasswordHasher.Verify("pw", hash, salt, 900_000));
        Assert.False(PasswordHasher.Verify("pw", hash, salt, 900_000));
        Assert.InRange(elapsed, 0, 25);
    }

    [Fact]
    public async Task Login_unknown_account_and_wrong_password_both_invoke_kdf()
    {
        var store = MemoryAccountStore.InMemory();
        var service = NewService(store);
        Assert.True(service.Register("victim", RegisterPassword).Ok);

        long unknownMs = await TimeLoginAsync(() => service.LoginAsync("nobody", "wrongpass9", Peer));
        long wrongMs = await TimeLoginAsync(() => service.LoginAsync("victim", "wrongpass9", Peer));

        Assert.InRange(unknownMs, 40, 30_000);
        Assert.InRange(wrongMs, 40, 30_000);
    }

    [Fact]
    public async Task Login_legacy_hash_is_rehashed_to_phc_after_success()
    {
        byte[] saltBytes = RandomNumberGenerator.GetBytes(16);
        int legacyIterations = 10_000;
        byte[] digest = Rfc2898DeriveBytes.Pbkdf2(LegacyPassword, saltBytes, legacyIterations, HashAlgorithmName.SHA256, 32);
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(
            AddAccountStatus.Created,
            store.TryAddAccount(
                "legacy",
                Convert.ToBase64String(digest),
                Convert.ToBase64String(saltBytes),
                legacyIterations,
                email: null));

        var service = NewService(store);
        var login = await service.LoginAsync("legacy", LegacyPassword, Peer);
        Assert.True(login.Ok, login.Message);

        Assert.True(store.TryGetCredential("legacy", out var cred));
        Assert.True(PasswordHasher.IsPhcCredential(cred.PasswordHash));
        Assert.False(PasswordHasher.NeedsRehash(cred.PasswordHash, cred.PasswordSalt, cred.Iterations));
        Assert.True(PasswordHasher.Verify(LegacyPassword, cred.PasswordHash, cred.PasswordSalt, cred.Iterations));
    }

    [Fact]
    public void Password_policy_is_shared_between_tcp_and_http_register()
    {
        Assert.Null(PasswordPolicy.ValidateNewPassword(RegisterPassword, "player_one", ""));
        Assert.Equal("invalid_password", PasswordPolicy.ValidateNewPassword("short", "player_one", ""));
        Assert.Equal("invalid_password", LandingAuth.RegisterPasswordError("short", "player_one", ""));
        Assert.Equal("password_too_common", PasswordPolicy.ValidateNewPassword("password1234", "player_one", ""));
        Assert.Equal("password_too_common", LandingAuth.RegisterPasswordError("password1234", "player_one", ""));

        Assert.Equal("invalid_password", PasswordPolicy.ValidateLoginPassword(""));
        Assert.Null(PasswordPolicy.ValidateLoginPassword("legacy9"));
        Assert.Null(LandingAuth.LoginPasswordError("legacy9"));
    }

    static long TimeKdf(Func<bool> work)
    {
        var sw = Stopwatch.StartNew();
        _ = work();
        sw.Stop();
        return sw.ElapsedMilliseconds;
    }

    static async Task<long> TimeLoginAsync(Func<Task<LoginResult<string>>> work)
    {
        var sw = Stopwatch.StartNew();
        _ = await work();
        sw.Stop();
        return sw.ElapsedMilliseconds;
    }
}