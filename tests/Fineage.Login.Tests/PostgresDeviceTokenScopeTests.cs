using System.Security.Cryptography;
using System.Text;
using Fineage.Accounts;
using Fineage.Login;
using Fineage.Testing.Postgres;
using Npgsql;
using Xunit;

namespace Fineage.Login.Tests;

/// <summary>Device token scope + read-only web validation against real PostgreSQL (migration 036).</summary>
[Trait("Category", "Integration")]
[Collection(nameof(PostgresLoginIntegrationCollection))]
[Trait("Category", "Postgres")]
public sealed class PostgresDeviceTokenScopeTests
{
    [Fact]
    public void Migration_036_defaults_existing_rows_to_game_scope()
    {
        using var db = PostgresTestSchema.Create();
        db.EnsureMigrated();
        string suffix = db.Suffix;
        string account = "pgdt" + suffix;
        SeedAccount(db, account);

        byte[] hash = RandomHash();
        DateTimeOffset issued = DateTimeOffset.UtcNow;
        DateTimeOffset expires = issued.AddDays(30);
        db.Execute(
            """
            INSERT INTO account_device_tokens (
                account_id, device_id, token_hash, issued_at, expires_at)
            VALUES (@account, @device, @hash, @issued, @expires)
            """,
            ("account", account),
            ("device", "legacy-device"),
            ("hash", hash),
            ("issued", issued),
            ("expires", expires));

        Assert.Equal(DeviceTokenScopeRules.GameValue, db.ScalarText(
            "SELECT scope FROM account_device_tokens WHERE account_id = @account AND device_id = @device",
            ("account", account),
            ("device", "legacy-device")));
    }

    [Fact]
    public void Web_validator_accepts_web_token_and_refuses_game_wrong_hash_device_expired_revoked()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        string suffix = db.Suffix;
        string account = "pgval" + suffix;
        string device = "shared-device";
        SeedAccount(db, account);

        var hasher = DeviceTokenHasher.LoadRequiredFromEnvironment();
        string plainWeb = DeviceTokenHasher.IssueToken();
        byte[] webHash = hasher.HashToken(plainWeb);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset webExpires = now.AddHours(24);
        Assert.True(store.UpsertDeviceToken(account, device, null, webHash, now, webExpires, DeviceTokenScope.Web));

        string plainGame = DeviceTokenHasher.IssueToken();
        byte[] gameHash = hasher.HashToken(plainGame);
        Assert.True(store.UpsertDeviceToken(account, device + "-game", null, gameHash, now, now.AddDays(30), DeviceTokenScope.Game));

        var validator = ValidatorFor(store);

        Assert.Equal(DeviceTokenValidateStatus.Valid,
            store.TryValidateWebDeviceToken(device, webHash, now, out string resolved));
        Assert.Equal(account, resolved);

        byte[] wrongHash = hasher.HashToken(DeviceTokenHasher.IssueToken());
        Assert.Equal(DeviceTokenValidateStatus.Invalid,
            store.TryValidateWebDeviceToken(device, wrongHash, now, out _));

        Assert.Equal(DeviceTokenValidateStatus.Invalid,
            store.TryValidateWebDeviceToken("wrong-device", webHash, now, out _));

        Assert.Equal(DeviceTokenValidateStatus.Invalid,
            store.TryValidateWebDeviceToken(device, gameHash, now, out _));

        DateTimeOffset afterExpiry = webExpires.AddTicks(1);
        Assert.Equal(DeviceTokenValidateStatus.Invalid,
            store.TryValidateWebDeviceToken(device, webHash, afterExpiry, out _));

        Assert.True(store.RevokeDeviceToken(account, device, now.AddMinutes(1)));
        Assert.Equal(DeviceTokenValidateStatus.Invalid,
            store.TryValidateWebDeviceToken(device, webHash, now.AddMinutes(2), out _));

        Assert.Equal(DeviceTokenValidator.Outcome.Unauthorized,
            validator.AuthenticateWeb($"Bearer {plainGame}", device + "-game", null).Kind);
    }

    [Fact]
    public void Game_token_renewal_leaves_web_row_completely_unchanged()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        string suffix = db.Suffix;
        string account = "pgrot" + suffix;
        string device = "same-id";
        SeedAccount(db, account);

        var hasher = DeviceTokenHasher.LoadRequiredFromEnvironment();
        string webPlain = DeviceTokenHasher.IssueToken();
        byte[] webHash = hasher.HashToken(webPlain);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Assert.True(store.UpsertDeviceToken(account, device, null, webHash, now, now.AddHours(24), DeviceTokenScope.Web));

        DeviceTokenRow before = ReadRow(db, account, device);

        byte[] newGameHash = hasher.HashToken(DeviceTokenHasher.IssueToken());

        // Present the web token hash as a game renewal would; scope = game must not match, row must stay identical.
        DeviceTokenRotateStatus rotate = store.TryRotateDeviceToken(
            account,
            device,
            webHash,
            newGameHash,
            now,
            now.AddDays(30),
            out _);

        Assert.Equal(DeviceTokenRotateStatus.Invalid, rotate);
        DeviceTokenRow after = ReadRow(db, account, device);
        AssertRowsEqual(before, after);
    }

    [Fact]
    public void Two_accounts_same_device_id_resolve_to_the_matching_account()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        string suffix = db.Suffix;
        string accountA = "pgdaa" + suffix;
        string accountB = "pgdab" + suffix;
        const string device = "browser-shared-id";
        SeedAccount(db, accountA);
        SeedAccount(db, accountB);

        var hasher = DeviceTokenHasher.LoadRequiredFromEnvironment();
        byte[] hashA = hasher.HashToken(DeviceTokenHasher.IssueToken());
        byte[] hashB = hasher.HashToken(DeviceTokenHasher.IssueToken());
        DateTimeOffset now = DateTimeOffset.UtcNow;
        DateTimeOffset expires = now.AddHours(24);

        Assert.True(store.UpsertDeviceToken(accountA, device, null, hashA, now, expires, DeviceTokenScope.Web));
        Assert.True(store.UpsertDeviceToken(accountB, device, null, hashB, now, expires, DeviceTokenScope.Web));

        Assert.Equal(DeviceTokenValidateStatus.Valid,
            store.TryValidateWebDeviceToken(device, hashA, now, out string resolvedA));
        Assert.Equal(accountA, resolvedA);

        Assert.Equal(DeviceTokenValidateStatus.Valid,
            store.TryValidateWebDeviceToken(device, hashB, now, out string resolvedB));
        Assert.Equal(accountB, resolvedB);
    }

    [Fact]
    public void Read_only_web_validation_does_not_mutate_postgres_row()
    {
        using var db = PostgresTestSchema.Create();
        using var store = db.OpenStore();
        string suffix = db.Suffix;
        string account = "pgro" + suffix;
        string device = "ro-device";
        SeedAccount(db, account);

        var hasher = DeviceTokenHasher.LoadRequiredFromEnvironment();
        string plain = DeviceTokenHasher.IssueToken();
        byte[] hash = hasher.HashToken(plain);
        DateTimeOffset now = DateTimeOffset.UtcNow;
        Assert.True(store.UpsertDeviceToken(account, device, null, hash, now, now.AddHours(24), DeviceTokenScope.Web));

        DeviceTokenRow before = ReadRow(db, account, device);
        var validator = ValidatorFor(store);

        Parallel.For(0, 8, _ =>
        {
            Assert.Equal(
                DeviceTokenValidator.Outcome.Authorized,
                validator.AuthenticateWeb($"Bearer {plain}", device, null).Kind);
        });

        DeviceTokenRow after = ReadRow(db, account, device);
        AssertRowsEqual(before, after);
    }

    static void AssertRowsEqual(DeviceTokenRow before, DeviceTokenRow after)
    {
        Assert.Equal(before.Scope, after.Scope);
        Assert.Equal(before.TokenHash, after.TokenHash);
        Assert.Equal(before.PreviousTokenHash, after.PreviousTokenHash);
        Assert.Equal(before.IssuedAt, after.IssuedAt);
        Assert.Equal(before.ExpiresAt, after.ExpiresAt);
        Assert.Equal(before.RevokedAt, after.RevokedAt);
    }

    static DeviceTokenValidator ValidatorFor(IAccountStore store)
    {
        var deps = LoginServiceDependencies.Create(TimeProvider.System);
        return new DeviceTokenValidator(
            store,
            deps.DeviceTokens.Hasher,
            WorldStatePunishments.Gate(store),
            deps.Time);
    }

    static void SeedAccount(PostgresTestSchema db, string account)
    {
        using var store = db.OpenStore();
        (string hash, string salt, int iterations) = PasswordHasher.Hash("secretsecret1");
        Assert.Equal(AddAccountStatus.Created, store.TryAddAccount(account, hash, salt, iterations, null));
    }

    static byte[] RandomHash()
    {
        byte[] bytes = new byte[32];
        RandomNumberGenerator.Fill(bytes);
        return bytes;
    }

    readonly record struct DeviceTokenRow(
        string Scope,
        byte[] TokenHash,
        byte[]? PreviousTokenHash,
        DateTimeOffset IssuedAt,
        DateTimeOffset ExpiresAt,
        DateTimeOffset? RevokedAt)
    {
        public static DeviceTokenRow Load(NpgsqlConnection conn, string account, string device)
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText =
                """
                SELECT scope, token_hash, previous_token_hash, issued_at, expires_at, revoked_at
                FROM account_device_tokens
                WHERE account_id = @account AND device_id = @device
                """;
            cmd.Parameters.AddWithValue("account", account);
            cmd.Parameters.AddWithValue("device", device);
            using var reader = cmd.ExecuteReader();
            Assert.True(reader.Read());
            return new DeviceTokenRow(
                reader.GetString(0),
                reader.GetFieldValue<byte[]>(1),
                reader.IsDBNull(2) ? null : reader.GetFieldValue<byte[]>(2),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(3), DateTimeKind.Utc)),
                new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(4), DateTimeKind.Utc)),
                reader.IsDBNull(5)
                    ? null
                    : new DateTimeOffset(DateTime.SpecifyKind(reader.GetDateTime(5), DateTimeKind.Utc)));
        }
    }

    static DeviceTokenRow ReadRow(PostgresTestSchema db, string account, string device)
    {
        using var conn = db.OpenConnection();
        return DeviceTokenRow.Load(conn, account, device);
    }
}