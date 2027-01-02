using System.Security.Cryptography;
using Fineage.Accounts;
using Fineage.Game.Punishment;
using Fineage.Game.Verification;
using Xunit;

namespace Fineage.Login.Tests;

public sealed class AccountVerificationIdentityPolicyTests
{
    [Fact]
    public void Rejects_phone_bound_to_another_account()
    {
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("owner", "h", "s", 1, null));
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("applicant", "h2", "s2", 1, null));
        byte[] salt = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16];
        var hasher = new PhoneVerificationHasher(Convert.FromBase64String(Convert.ToBase64String(RandomNumberGenerator.GetBytes(32))));
        byte[] hash = hasher.HashNormalizedPhone("+15550001111", salt);
        Assert.True(store.TrySetAccountVerification("owner", 10, hash, salt, DateTimeOffset.UtcNow, false));

        AccountVerificationIdentityRefusal refusal = AccountVerificationIdentityPolicy.CheckContactBinding(
            store,
            WorldStatePunishments.Gate(store),
            hasher,
            nowUnixMs: 0,
            account: "applicant",
            telegramUserId: 99,
            "+15550001111",
            AccountVerificationSnapshot.Unverified);

        Assert.Equal(AccountVerificationIdentityRefusal.PhoneUsedByOtherAccount, refusal);
    }

    [Fact]
    public void Rejects_phone_linked_to_banned_account()
    {
        byte[] pepper = RandomNumberGenerator.GetBytes(32);
        var hasher = new PhoneVerificationHasher(pepper);
        var store = MemoryAccountStore.InMemory();
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("banned", "h", "s", 1, null));
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount("applicant", "h2", "s2", 1, null));
        byte[] salt = PhoneVerificationHasher.CreateSalt();
        byte[] hash = hasher.HashNormalizedPhone("+15559998888", salt);
        Assert.True(store.TrySetAccountVerification("banned", 1, hash, salt, DateTimeOffset.UtcNow, false));
        var snapshot = new PunishmentSnapshot
        {
            Rows =
            [
                new PunishmentRow
                {
                    Key = "banned",
                    Affect = PunishmentAffect.Account,
                    Type = PunishmentType.Ban,
                    Reason = "test",
                },
            ],
        };
        store.CommitEconomy([], [], [
            new WorldStateDocument(
                PunishmentStateJson.System,
                PunishmentStateJson.SchemaVersion,
                2,
                System.Text.Json.JsonSerializer.Serialize(snapshot, PunishmentStateJson.Options)),
        ]);

        AccountVerificationIdentityRefusal refusal = AccountVerificationIdentityPolicy.CheckContactBinding(
            store,
            WorldStatePunishments.Gate(store),
            hasher,
            nowUnixMs: 0,
            account: "applicant",
            telegramUserId: 9,
            "+15559998888",
            AccountVerificationSnapshot.Unverified);

        Assert.Equal(AccountVerificationIdentityRefusal.IdentityLinkedToBannedAccount, refusal);
    }
}