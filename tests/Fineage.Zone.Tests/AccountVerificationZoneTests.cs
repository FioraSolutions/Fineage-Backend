using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Punishment;
using Fineage.Game.Verification;
using Fineage.Login;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class AccountVerificationZoneTests
{
    [Fact]
    public async Task Past_trial_unverified_account_cannot_enter_when_enforcement_enabled()
    {
        string? prior = Environment.GetEnvironmentVariable(AccountVerificationSettings.RequireVerificationVariable);
        Environment.SetEnvironmentVariable(AccountVerificationSettings.RequireVerificationVariable, "true");
        try
        {
            var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled);
            const string account = "verifygate";
            var login = new LoginService(
                bench.Store,
                new ZoneTicketStore(bench.Store, bench.World.SessionOwner),
                WorldStatePunishments.Gate(bench.Store),
                LoginServiceDependencies.Create(bench.Now));
            Assert.True(login.Register(account, "passpass1234").Ok);
            Assert.True(bench.Store.TrySetTotalPlaytimeSeconds(account, 40_000));
            Assert.Equal(
                CreateCharacterStatus.Ok,
                bench.Store.TryAddCharacter(account, "GateHero", HumanClasses.Fighter, 0, 0, out var created, level: 5));
            var ticket = login.Select(account, created!.Id);
            Assert.True(ticket.Ok && ticket.Value != null);
            var session = new ZoneSession();
            ZoneHandoffTestKit.BindSessionFromHandoff(
                session,
                bench.Store,
                bench.World.SessionOwner,
                ticket.Value!,
                bench.Now(),
                bench.World);
            Assert.False(await bench.World.TryEnterAsync(session, CancellationToken.None));
            Assert.Equal("account.verification.required", session.EnterRefusal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AccountVerificationSettings.RequireVerificationVariable, prior);
        }
    }
}