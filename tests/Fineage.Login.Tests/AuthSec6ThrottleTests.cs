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
            new KdfBudget(new KdfBudgetSettings(maxConcurrent: 32, maxQueueDepth: 64)),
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
    public async Task Parallel_logins_respect_kdf_budget_and_reject_overflow()
    {
        int maxConcurrent = 4;
        var store = MemoryAccountStore.InMemory();
        var tokens = new HandoffTokens(HandoffTokens.DefaultSecret);
        var kdf = new KdfBudget(new KdfBudgetSettings(maxConcurrent, maxQueueDepth: 0));
        var service = new LoginService(store, tokens, new LoginServiceDependencies(
            new AuthThrottlePolicy(AuthThrottleSettings.Standard, TimeProvider.System),
            kdf,
            TimeProvider.System));
        Assert.True(service.Register("load", "pass1234").Ok);

        var gate = new ManualResetEventSlim(false);
        int peak = 0;
        var tasks = Enumerable.Range(0, 1000).Select(_ => Task.Run(async () =>
        {
            gate.Wait();
            var result = await service.LoginAsync("load", "wrong", IpA);
            Assert.True(result.Code is "invalid_credentials" or "server_busy", result.Code);
            int active = kdf.ActiveCount;
            int observed;
            do
            {
                observed = peak;
                if (active <= observed)
                    break;
            } while (Interlocked.CompareExchange(ref peak, active, observed) != observed);
        })).ToArray();

        gate.Set();
        await Task.WhenAll(tasks);
        Assert.True(peak <= maxConcurrent, $"peak KDF concurrency {peak} exceeded budget {maxConcurrent}");
        Assert.True(kdf.PeakConcurrency <= maxConcurrent);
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