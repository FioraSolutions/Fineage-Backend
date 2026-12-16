using Fineage.Accounts;
using Fineage.Game;
using Fineage.Testing.Postgres;
using Xunit;

namespace Fineage.Login.Tests;

[Collection("Handoff environment")]
public sealed class HandoffSecretEnvTests
{
    [Fact]
    public void FromEnvironment_throws_when_secret_missing()
    {
        string? priorSecret = Environment.GetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, null);
            var ex = Assert.Throws<InvalidOperationException>(() => HandoffTokens.FromEnvironment());
            Assert.Contains(HandoffTokens.SecretEnvironmentVariable, ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, priorSecret);
        }
    }

    [Fact]
    public void FromEnvironment_throws_when_secret_shorter_than_32_bytes()
    {
        string? priorSecret = Environment.GetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, "1234567890123456");
            var ex = Assert.Throws<InvalidOperationException>(() => HandoffTokens.FromEnvironment());
            Assert.Contains(HandoffTokens.SecretEnvironmentVariable, ex.Message, StringComparison.Ordinal);
            Assert.Contains("32", ex.Message, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, priorSecret);
        }
    }

    [Fact]
    public void FromEnvironment_succeeds_with_valid_secret()
    {
        string? priorSecret = Environment.GetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, HandoffTestSecrets.Primary);
            var tokens = HandoffTokens.FromEnvironment();
            Assert.NotNull(tokens);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, priorSecret);
        }
    }

    [Fact]
    public void Handoff_token_signed_with_secret_a_is_rejected_by_secret_b()
    {
        var loginAt = DateTimeOffset.UnixEpoch.AddDays(1);
        var issuer = new HandoffTokens(HandoffTestSecrets.Primary);
        var verifier = new HandoffTokens(HandoffTestSecrets.Secondary);
        var hero = new CharacterRecord(
            Id: 1,
            Name: "Hero",
            Account: "alice",
            ClassId: HumanClasses.Fighter,
            Race: HumanClasses.RaceHuman,
            Sex: HumanClasses.SexMale,
            Level: 1,
            CreatedAt: DateTimeOffset.UnixEpoch,
            LastAccess: DateTimeOffset.UnixEpoch);
        var ticket = issuer.Issue(hero, loginAt);
        Assert.Equal(HandoffTokens.ValidateStatus.Invalid, verifier.Validate(ticket.Token, loginAt, out _));
    }

    [Fact]
    public void MemoryHandoffStore_FromEnvironment_builds_when_env_valid()
    {
        string? priorSecret = Environment.GetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable);
        try
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, HandoffTestSecrets.Primary);
            var store = MemoryHandoffStore.FromEnvironment();
            Assert.NotNull(store.Tokens);
        }
        finally
        {
            Environment.SetEnvironmentVariable(HandoffTokens.SecretEnvironmentVariable, priorSecret);
        }
    }
}