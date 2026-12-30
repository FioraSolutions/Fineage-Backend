using Fineage.Game.Punishment;

namespace Fineage.Accounts;

/// <summary>
/// Read-only validation for <see cref="DeviceTokenScope.Web"/> device tokens (cabinet and web logout).
/// Game-scoped tokens always fail validation here.
/// </summary>
public sealed class DeviceTokenValidator
{
    public const string UnauthorizedErrorCode = "invalid_credentials";

    readonly IAccountStore _store;
    readonly DeviceTokenHasher _hasher;
    readonly AccountBanGate _accountBans;
    readonly TimeProvider _time;

    public DeviceTokenValidator(
        IAccountStore store,
        DeviceTokenHasher hasher,
        AccountBanGate accountBans,
        TimeProvider time)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _hasher = hasher ?? throw new ArgumentNullException(nameof(hasher));
        _accountBans = accountBans ?? throw new ArgumentNullException(nameof(accountBans));
        _time = time ?? throw new ArgumentNullException(nameof(time));
    }

    public enum Outcome
    {
        Unauthorized,
        Banned,
        Authorized,
    }

    public readonly record struct Result(Outcome Kind, string? Account, string? BanMessage);

    /// <summary>Cabinet reads: valid web token required; banned accounts get <see cref="Outcome.Banned"/>.</summary>
    public Result AuthenticateWeb(string? bearerToken, string? deviceId, string? claimedAccount)
    {
        if (!TryResolveWebToken(bearerToken, deviceId, claimedAccount, out string account, out DateTimeOffset now))
            return new Result(Outcome.Unauthorized, null, null);

        long nowUnixMs = now.ToUnixTimeMilliseconds();
        if (_accountBans.IsAccountLoginBanned(account, nowUnixMs, out string banMessage))
            return new Result(Outcome.Banned, account, banMessage);

        return new Result(Outcome.Authorized, account, null);
    }

    /// <summary>Logout: same web token checks as cabinet, but no ban gate (token may be revoked while banned).</summary>
    public bool TryResolveWebToken(
        string? bearerToken,
        string? deviceId,
        string? claimedAccount,
        out string account)
    {
        if (!TryResolveWebToken(bearerToken, deviceId, claimedAccount, out account, out _))
        {
            account = "";
            return false;
        }

        return true;
    }

    bool TryResolveWebToken(
        string? bearerToken,
        string? deviceId,
        string? claimedAccount,
        out string account,
        out DateTimeOffset now)
    {
        account = "";
        now = default;
        if (DeviceTokenIds.ValidateDeviceId(deviceId, out string validDevice) is not null)
            return false;

        if (!TryHashBearer(bearerToken, out byte[] presented))
            return false;

        now = _time.GetUtcNow();
        DeviceTokenValidateStatus status = _store.TryValidateWebDeviceToken(validDevice, presented, now, out account);
        if (status != DeviceTokenValidateStatus.Valid || string.IsNullOrEmpty(account))
            return false;

        if (claimedAccount != null && !ClaimedAccountMatches(_store, claimedAccount, account))
            return false;

        return true;
    }

    bool TryHashBearer(string? bearerToken, out byte[] presented)
    {
        presented = [];
        if (string.IsNullOrWhiteSpace(bearerToken))
            return false;

        ReadOnlySpan<char> tokenSpan = bearerToken.AsSpan().Trim();
        if (tokenSpan.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            tokenSpan = tokenSpan["Bearer ".Length..].Trim();
        if (tokenSpan.IsEmpty)
            return false;

        try
        {
            presented = _hasher.HashToken(tokenSpan.ToString());
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    static bool ClaimedAccountMatches(IAccountStore store, string claimed, string tokenAccount)
    {
        string trimmed = claimed.Trim();
        if (AccountLoginNames.EqualsNormalized(trimmed, tokenAccount))
            return true;
        if (!trimmed.Contains('@', StringComparison.Ordinal))
            return false;
        string mail = trimmed.ToLowerInvariant();
        return store.TryGetCredentialByEmail(mail, out AccountCredential cred)
            && AccountLoginNames.EqualsNormalized(cred.AccountName, tokenAccount);
    }
}