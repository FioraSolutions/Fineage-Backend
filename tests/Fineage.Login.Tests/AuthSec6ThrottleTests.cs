using System.Net;
using System.Net.Sockets;
using Fineage.Accounts;
using Fineage.Login.Net;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Testing;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>SEC-6 (#1311) authentication throttling and KDF budget.</summary>
public sealed class AuthSec6ThrottleTests
{
    static readonly IPEndPoint IpA = new(IPAddress.Parse("203.0.113.10"), 0);
    static readonly IPEndPoint IpB = new(IPAddress.Parse("203.0.113.20"), 0);
    static readonly IPEndPoint IpNat = new(IPAddress.Parse("198.51.100.44"), 0);

    [Fact]
    public async Task Five_wrong_passwords_from_ipA_do_not_block_owner_from_ipB()
    {
        var store = MemoryAccountStore.InMemory();
        var tokens = new HandoffTokens(HandoffTokens.DefaultSecret);
        var time = new FakeTimeProvider(DateTimeOffset.Parse("2026-01-01T00:00:00Z"));
        var settings = new AuthThrottleSettings(
            keyStoreCapacity: 1024,
            failureWindowSeconds: 300,
            maxFailuresBeforeReject: 100,
            delayMillisecondsPerFailure: 0,
            maxDelayMilliseconds: 0);
        var deps = new LoginServiceDependencies(
            new AuthThrottlePolicy(settings, time),
            new KdfBudget(new KdfBudgetSettings(maxInFlight: 32)),
            time);
        var service = new LoginService(store, tokens, deps);
        Assert.True(service.Register("victim", "goodpass12").Ok);

        for (int i = 0; i < 5; i++)
        {
            var bad = await service.LoginAsync("victim", "wrong", IpA);
            Assert.Equal("invalid_credentials", bad.Code);
        }

        var ok = await service.LoginAsync("victim", "goodpass12", IpB);
        Assert.True(ok.Ok, ok.Message);
    }

    [Fact]
    public async Task Second_auth_on_same_tcp_after_failure_is_impossible()
    {
        var service = new LoginService(
            MemoryAccountStore.InMemory(),
            new HandoffTokens(HandoffTokens.DefaultSecret),
            LoginServiceDependencies.Create(TimeProvider.System));
        Assert.True(service.Register("solo", "pass1234").Ok);
        var server = new NetLoginServer(service, TimeProvider.System);
        await using var link = await NetLink.OpenAsync(server);

        await link.SendAsync(
            NetOpcode.Hello,
            NetCodec.EncodeHello(new HelloMsg
            {
                Major = 1,
                Minor = 0,
                ClientName = "tests",
                FeatureFlags = ProtocolCapabilities.FeatureSession | ProtocolCapabilities.FeatureLobby
            }));
        Assert.Equal(NetOpcode.HelloAck, (await link.ReadForTestAsync()).Opcode);

        await link.SendAsync(NetOpcode.Auth, NetCodec.EncodeAuth(new AuthMsg { Account = "solo", Password = "bad" }));
        Assert.Equal(NetOpcode.AuthResult, (await link.ReadForTestAsync()).Opcode);

        await Assert.ThrowsAnyAsync<IOException>(async () =>
        {
            await link.SendAsync(NetOpcode.Auth, NetCodec.EncodeAuth(new AuthMsg { Account = "solo", Password = "pass1234" }));
            _ = await link.ReadForTestAsync();
        });
    }

    [Fact]
    public async Task Login_and_email_share_one_account_throttle_budget()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("alice", "x", "y", 10_000, "alice@example.com"));
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var throttle = new AuthThrottlePolicy(
            new AuthThrottleSettings(256, 300, maxFailuresBeforeReject: 3, delayMillisecondsPerFailure: 0, maxDelayMilliseconds: 0),
            time);
        var service = new LoginService(
            store,
            new HandoffTokens(HandoffTokens.DefaultSecret),
            new LoginServiceDependencies(throttle, new KdfBudget(KdfBudgetSettings.Standard), time));

        for (int i = 0; i < 3; i++)
        {
            var byName = await service.LoginAsync("alice", "wrong", IpA);
            Assert.Equal("invalid_credentials", byName.Code);
        }

        var byEmail = await service.LoginAsync("alice@example.com", "wrong", IpA);
        Assert.Equal("rate_limited", byEmail.Code);
    }

    [Fact]
    public async Task Unknown_account_throttle_key_is_case_insensitive()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var throttle = new AuthThrottlePolicy(
            new AuthThrottleSettings(256, 300, maxFailuresBeforeReject: 3, delayMillisecondsPerFailure: 0, maxDelayMilliseconds: 0),
            time);
        var service = new LoginService(
            MemoryAccountStore.InMemory(),
            new HandoffTokens(HandoffTokens.DefaultSecret),
            new LoginServiceDependencies(throttle, new KdfBudget(KdfBudgetSettings.Standard), time));

        for (int i = 0; i < 3; i++)
        {
            var upper = await service.LoginAsync("ALICE", "wrong", IpA);
            Assert.Equal("invalid_credentials", upper.Code);
        }

        var lower = await service.LoginAsync("alice", "wrong", IpA);
        Assert.Equal("rate_limited", lower.Code);
    }

    [Fact]
    public async Task Shared_nat_noise_does_not_block_other_accounts_on_same_ip()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var throttle = new AuthThrottlePolicy(
            new AuthThrottleSettings(256, 300, maxFailuresBeforeReject: 100, delayMillisecondsPerFailure: 0, maxDelayMilliseconds: 0),
            time);
        var service = new LoginService(
            MemoryAccountStore.InMemory(),
            new HandoffTokens(HandoffTokens.DefaultSecret),
            new LoginServiceDependencies(throttle, new KdfBudget(KdfBudgetSettings.Standard), time));
        Assert.True(service.Register("victim", "goodpass12").Ok);
        Assert.True(service.Register("neighbor", "otherpass12").Ok);

        for (int i = 0; i < 25; i++)
        {
            var noise = await service.LoginAsync($"noise{i}", "wrong", IpNat);
            Assert.Equal("invalid_credentials", noise.Code);
        }

        var victim = await service.LoginAsync("victim", "goodpass12", IpNat);
        Assert.True(victim.Ok, victim.Message);
        var neighbor = await service.LoginAsync("neighbor", "otherpass12", IpNat);
        Assert.True(neighbor.Ok, neighbor.Message);
    }

    [Fact]
    public async Task Successful_login_softens_shared_ip_counters_for_nat()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var throttle = new AuthThrottlePolicy(
            new AuthThrottleSettings(256, 300, maxFailuresBeforeReject: 2, delayMillisecondsPerFailure: 0, maxDelayMilliseconds: 0),
            time);
        var service = new LoginService(
            MemoryAccountStore.InMemory(),
            new HandoffTokens(HandoffTokens.DefaultSecret),
            new LoginServiceDependencies(throttle, new KdfBudget(KdfBudgetSettings.Standard), time));
        Assert.True(service.Register("good", "goodpass12").Ok);
        Assert.True(service.Register("next", "otherpass12").Ok);

        await service.LoginAsync("ghost", "wrong", IpNat);
        await service.LoginAsync("ghost", "wrong", IpNat);

        var ok = await service.LoginAsync("good", "goodpass12", IpNat);
        Assert.True(ok.Ok, ok.Message);

        var after = await service.LoginAsync("next", "otherpass12", IpNat);
        Assert.True(after.Ok, after.Message);
    }

    [Fact]
    public async Task Parallel_logins_respect_kdf_budget_and_reject_overflow()
    {
        const int maxInFlight = 4;
        var store = MemoryAccountStore.InMemory();
        var tokens = new HandoffTokens(HandoffTokens.DefaultSecret);
        var kdf = new KdfBudget(new KdfBudgetSettings(maxInFlight));
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var throttle = new AuthThrottlePolicy(
            new AuthThrottleSettings(keyStoreCapacity: 16_384, 300, maxFailuresBeforeReject: 10_000, delayMillisecondsPerFailure: 0, maxDelayMilliseconds: 0),
            time);
        var service = new LoginService(store, tokens, new LoginServiceDependencies(throttle, kdf, time));
        const int attemptCount = 32;
        for (int i = 0; i < attemptCount; i++)
            Assert.True(service.Register($"load{i}", "pass1234").Ok);

        var start = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        Task<LoginResult<string>>[] tasks = new Task<LoginResult<string>>[attemptCount];
        for (int i = 0; i < attemptCount; i++)
        {
            int index = i;
            tasks[i] = Task.Run(async () =>
            {
                await start.Task.ConfigureAwait(false);
                return await service.LoginAsync($"load{index}", "wrong", IpA).ConfigureAwait(false);
            });
        }

        start.SetResult();

        LoginResult<string>[] results = await Task.WhenAll(tasks);
        foreach (LoginResult<string> result in results)
            Assert.True(result.Code is "invalid_credentials" or "server_busy" or "rate_limited", result.Code);

        Assert.InRange(kdf.PeakConcurrency, 1, maxInFlight);
        Assert.All(results, r => Assert.True(r.Code is "invalid_credentials" or "server_busy" or "rate_limited", r.Code));
    }

    [Fact]
    public void Bounded_throttle_store_does_not_grow_past_capacity()
    {
        var time = new FakeTimeProvider(DateTimeOffset.UnixEpoch);
        var policy = new AuthThrottlePolicy(
            new AuthThrottleSettings(keyStoreCapacity: 1000, 300, 100, 0, 0),
            time);
        var remote = new IPEndPoint(IPAddress.Loopback, 0);

        for (int i = 0; i < 100_000; i++)
            policy.RegisterFailure(remote, $"unknown-{i}");

        Assert.True(policy.KeyCount <= 1000);
    }
}