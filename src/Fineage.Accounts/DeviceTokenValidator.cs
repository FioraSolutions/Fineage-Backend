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

    /// <param name="claimedAccount">
    /// Optional <c>X-Fineage-Account</c> value. When present it must match the account on the token row.
    /// </param>
    public Result AuthenticateWeb(
        string? bearerToken,
        string? deviceId,
        string? claimedAccount)
    {
        if (DeviceTokenIds.ValidateDeviceId(deviceId, out string validDevice) is not null)
            return new Result(Outcome.Unauthorized, null, null);

        if (string.IsNullOrWhiteSpace(bearerToken))
            return new Result(Outcome.Unauthorized, null, null);

        ReadOnlySpan<char> tokenSpan = bearerToken.AsSpan().Trim();
        if (tokenSpan.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            tokenSpan = tokenSpan["Bearer ".Length..].Trim();
        if (tokenSpan.IsEmpty)
            return new Result(Outcome.Unauthorized, null, null);

        byte[] presented;
        try
        {
            presented = _hasher.HashToken(tokenSpan.ToString());
        }
        catch (ArgumentException)
        {
            return new Result(Outcome.Unauthorized, null, null);
        }

        DateTimeOffset now = _time.GetUtcNow();
        DeviceTokenValidateStatus status = _store.TryValidateWebDeviceToken(validDevice, presented, now, out string account);
        if (status != DeviceTokenValidateStatus.Valid || string.IsNullOrEmpty(account))
            return new Result(Outcome.Unauthorized, null, null);

        if (claimedAccount != null && !ClaimedAccountMatches(_store, claimedAccount, account))
            return new Result(Outcome.Unauthorized, null, null);

        long nowUnixMs = now.ToUnixTimeMilliseconds();
        if (_accountBans.IsAccountLoginBanned(account, nowUnixMs, out string banMessage))
            return new Result(Outcome.Banned, account, banMessage);

        return new Result(Outcome.Authorized, account, null);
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