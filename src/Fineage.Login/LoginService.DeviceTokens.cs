using System.Net;
using Fineage.Accounts;
using Fineage.Accounts.Security;
using Fineage.Net.Host;

namespace Fineage.Login;

public sealed record HttpLoginSuccess(
    string Username,
    DeviceTokenGrant? RememberDevice,
    DeviceTokenScope TokenScope);

public sealed partial class LoginService
{
    DeviceTokenGrant IssueDeviceToken(
        string account,
        string deviceId,
        string? deviceName,
        DeviceTokenScope scope)
    {
        DateTimeOffset now = _time.GetUtcNow();
        string token = DeviceTokenHasher.IssueToken();
        byte[] hash = _deviceTokens.Hasher.HashToken(token);
        TimeSpan ttl = scope == DeviceTokenScope.Web
            ? DeviceTokenScopeRules.WebTokenLifetime
            : _deviceTokens.Ttl;
        DateTimeOffset expires = now.Add(ttl);
        if (!_store.UpsertDeviceToken(account, deviceId, deviceName, hash, now, expires, scope))
            throw new InvalidOperationException($"device_token_store_failed account={account} deviceId={deviceId}");
        return new DeviceTokenGrant(deviceId, token, expires);
    }

    public async Task<LoginResult<HttpLoginSuccess>> LoginLandingPasswordAsync(
        string? usernameOrEmail,
        string? password,
        string? deviceId,
        string? deviceName,
        DeviceTokenScope deviceScope,
        EndPoint remote,
        CancellationToken cancellationToken = default)
    {
        string? validDevice = null;
        string? validName = null;
        if (deviceId != null)
        {
            if (DeviceTokenIds.ValidateDeviceId(deviceId, out string parsedDevice) is { } deviceError)
                return LoginResult<HttpLoginSuccess>.Fail(deviceError, "Device id was rejected.");
            validDevice = parsedDevice;
        }

        if (deviceName != null)
        {
            if (DeviceTokenIds.ValidateDeviceName(deviceName, out string? parsedName) is { } nameError)
                return LoginResult<HttpLoginSuccess>.Fail(nameError, "Device name was rejected.");
            validName = parsedName;
        }

        LoginResult<string> core = await LoginLandingAsync(usernameOrEmail, password, remote, cancellationToken)
            .ConfigureAwait(false);
        if (!core.Ok || core.Value == null)
            return LoginResult<HttpLoginSuccess>.Fail(core.Code, core.Message);

        DeviceTokenGrant? remember = null;
        if (validDevice != null)
            remember = IssueDeviceToken(core.Value, validDevice, validName, deviceScope);

        return LoginResult<HttpLoginSuccess>.Success(new HttpLoginSuccess(core.Value, remember, deviceScope));
    }

    public async Task<LoginResult<HttpLoginSuccess>> LoginLandingDeviceTokenAsync(
        string? usernameOrEmail,
        string? deviceId,
        string? deviceToken,
        EndPoint remote,
        CancellationToken cancellationToken = default)
    {
        if (LandingAuth.LoginIdError(usernameOrEmail, out string id) is { } idError)
            return LoginResult<HttpLoginSuccess>.Fail(idError, "Username or email was rejected.");
        if (DeviceTokenIds.ValidateDeviceId(deviceId, out string validDevice) is { } deviceError)
            return LoginResult<HttpLoginSuccess>.Fail(deviceError, "Device id was rejected.");
        if (string.IsNullOrWhiteSpace(deviceToken))
            return LoginResult<HttpLoginSuccess>.Fail("invalid_device_token", "Device token was rejected.");

        string throttleKey = ResolveAccountThrottleKey(id);
        AuthThrottleVerdict throttle = await _authThrottle
            .EvaluateBeforeAttemptAsync(remote, throttleKey, cancellationToken)
            .ConfigureAwait(false);
        if (throttle == AuthThrottleVerdict.Reject)
            return LoginResult<HttpLoginSuccess>.Fail("rate_limited", "Too many failed logins. Try again later.");

        if (!_store.TryGetCredential(id, out var cred) && !_store.TryGetCredentialByEmail(id, out cred))
            return LoginResult<HttpLoginSuccess>.Fail("invalid_credentials", "Unknown account or device token.");

        throttleKey = cred.AccountName;
        byte[] presented;
        try
        {
            presented = _deviceTokens.Hasher.HashToken(deviceToken);
        }
        catch (ArgumentException)
        {
            _authThrottle.RegisterFailure(remote, throttleKey);
            return LoginResult<HttpLoginSuccess>.Fail("invalid_credentials", "Unknown account or device token.");
        }

        string newPlain = DeviceTokenHasher.IssueToken();
        byte[] newHash = _deviceTokens.Hasher.HashToken(newPlain);
        DateTimeOffset now = _time.GetUtcNow();
        DateTimeOffset expires = now.Add(_deviceTokens.Ttl);
        var rotate = _store.TryRotateDeviceToken(
            cred.AccountName,
            validDevice,
            presented,
            newHash,
            now,
            expires,
            out DateTimeOffset storedExpires);

        switch (rotate)
        {
            case DeviceTokenRotateStatus.Ok:
                break;
            case DeviceTokenRotateStatus.Expired:
                _authThrottle.RegisterFailure(remote, throttleKey);
                return LoginResult<HttpLoginSuccess>.Fail("device_token_expired", "Device token expired.");
            case DeviceTokenRotateStatus.Revoked:
            case DeviceTokenRotateStatus.ReplayRevoked:
                SecurityEventLog.Write(
                    SecurityEvent.AuthRefused(
                        SecurityEventSurfaces.LoginHttp,
                        remote,
                        cred.AccountName,
                        rotate == DeviceTokenRotateStatus.ReplayRevoked ? "device_token_replay" : "device_token_revoked"));
                _authThrottle.RegisterFailure(remote, throttleKey);
                return LoginResult<HttpLoginSuccess>.Fail("invalid_credentials", "Unknown account or device token.");
            default:
                _authThrottle.RegisterFailure(remote, throttleKey);
                return LoginResult<HttpLoginSuccess>.Fail("invalid_credentials", "Unknown account or device token.");
        }

        long nowUnixMs = now.ToUnixTimeMilliseconds();
        if (_accountBans.IsAccountLoginBanned(cred.AccountName, nowUnixMs, out string banMessage))
            return LoginResult<HttpLoginSuccess>.Fail("account_banned", banMessage);

        _authThrottle.RegisterSuccess(remote, cred.AccountName);
        var grant = new DeviceTokenGrant(validDevice, newPlain, storedExpires);
        return LoginResult<HttpLoginSuccess>.Success(
            new HttpLoginSuccess(cred.AccountName, grant, DeviceTokenScope.Game));
    }

    public LoginResult<bool> WebLogout(string? authorizationHeader, string? deviceId, string? claimedAccount)
    {
        DeviceTokenValidator.Result auth = _webTokenValidator.AuthenticateWeb(
            authorizationHeader,
            deviceId,
            claimedAccount);
        if (auth.Kind == DeviceTokenValidator.Outcome.Banned)
            return LoginResult<bool>.Fail("account_banned", auth.BanMessage ?? "This account is banned from login.");
        if (auth.Kind != DeviceTokenValidator.Outcome.Authorized || auth.Account == null)
            return LoginResult<bool>.Fail(DeviceTokenValidator.UnauthorizedErrorCode, "Unauthorized.");

        if (DeviceTokenIds.ValidateDeviceId(deviceId, out string validDevice) is { } deviceError)
            return LoginResult<bool>.Fail(deviceError, "Device id was rejected.");

        DateTimeOffset now = _time.GetUtcNow();
        _store.RevokeDeviceToken(auth.Account, validDevice, now);
        return LoginResult<bool>.Success(true);
    }

    public LoginResult<int> RevokeDeviceTokenLanding(
        string? usernameOrEmail,
        string? password,
        string? deviceId,
        EndPoint remote)
    {
        if (LandingAuth.LoginIdError(usernameOrEmail, out string id) is { } idError)
            return LoginResult<int>.Fail(idError, "Username or email was rejected.");
        if (LandingAuth.LoginPasswordError(password) is { } passwordError)
            return LoginResult<int>.Fail(passwordError, "Password was rejected.");
        if (DeviceTokenIds.ValidateDeviceId(deviceId, out string validDevice) is { } deviceError)
            return LoginResult<int>.Fail(deviceError, "Device id was rejected.");

        LoginResult<string> login = LoginLanding(id, password, remote);
        if (!login.Ok || login.Value == null)
            return LoginResult<int>.Fail(login.Code, login.Message);

        DateTimeOffset now = _time.GetUtcNow();
        if (!_store.RevokeDeviceToken(login.Value, validDevice, now))
            return LoginResult<int>.Fail("device_not_found", "Device token was not active.");
        return LoginResult<int>.Success(1);
    }

    public LoginResult<int> RevokeAllDeviceTokensLanding(string? usernameOrEmail, string? password, EndPoint remote)
    {
        if (LandingAuth.LoginIdError(usernameOrEmail, out string id) is { } idError)
            return LoginResult<int>.Fail(idError, "Username or email was rejected.");
        if (LandingAuth.LoginPasswordError(password) is { } passwordError)
            return LoginResult<int>.Fail(passwordError, "Password was rejected.");

        LoginResult<string> login = LoginLanding(id, password, remote);
        if (!login.Ok || login.Value == null)
            return LoginResult<int>.Fail(login.Code, login.Message);

        int count = _store.RevokeAllDeviceTokens(login.Value, _time.GetUtcNow());
        return LoginResult<int>.Success(count);
    }
}