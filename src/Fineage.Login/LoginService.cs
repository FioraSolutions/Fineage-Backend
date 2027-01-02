using System.Net;
using System.Text.RegularExpressions;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Punishment;
using Fineage.Login.Cabinet;
using Fineage.Net.Host;
using Fineage.Protocol;

namespace Fineage.Login;

public sealed partial class LoginService
{
    readonly IAccountStore _store;
    readonly IHandoffStore _handoff;
    readonly CharacterLobbyService _lobby;
    readonly TimeProvider _time;
    readonly Action<string> _warn;
    readonly AuthThrottlePolicy _authThrottle;
    readonly KdfBudget _kdfBudget;
    readonly AccountBanGate _accountBans;
    readonly DeviceTokenPolicy _deviceTokens;
    readonly DeviceTokenValidator _webTokenValidator;

    public LoginService(
        IAccountStore store,
        IHandoffStore handoff,
        AccountBanGate accountBans,
        LoginServiceDependencies auth,
        GameData? game = null,
        int? deleteAfterDays = null,
        CharacterCreateOptions? create = null,
        Action<string>? warn = null,
        EconomyLedger? ledger = null,
        LedgerTxSequence? ledgerIds = null)
    {
        _store = store;
        _handoff = handoff ?? throw new ArgumentNullException(nameof(handoff));
        ArgumentNullException.ThrowIfNull(auth);
        _authThrottle = auth.AuthThrottle;
        _kdfBudget = auth.KdfBudget;
        _time = auth.Time;
        _warn = warn ?? (message => Console.WriteLine("[LOGIN] warning: " + message));
        _deviceTokens = auth.DeviceTokens;
        _webTokenValidator = new DeviceTokenValidator(
            store,
            auth.DeviceTokens.Hasher,
            accountBans,
            auth.Time);
        _accountBans = accountBans ?? throw new ArgumentNullException(nameof(accountBans));
        if (ledger != null ^ ledgerIds != null)
            throw new ArgumentException("Login ledger requires both EconomyLedger and LedgerTxSequence.");
        _lobby = new CharacterLobbyService(
            store,
            handoff,
            auth.Time,
            create,
            deleteAfterDays,
            game,
            warn ?? _warn,
            ledger,
            ledgerIds);
        _gameData = game ?? GameData.LoadDefault();
        _cabinetItems = new CabinetItemCatalog(_gameData.Items, warn ?? _warn);
        _cabinetRateLimiter = new CabinetAccountRateLimiter(
            new BoundedKeyedLimiter(LoginHttpRegistrationLimits.KeyStoreCapacity),
            auth.Time);
    }

    /// <summary>Class ids this service will create. Defaults to every datapack base class.</summary>
    public IReadOnlySet<int> CreatableClassIds => _lobby.CreatableClassIds;

    public DeviceTokenValidator WebTokenValidator => _webTokenValidator;

    internal IAccountStore Store => _store;

    internal AccountBanGate AccountBans => _accountBans;

    public bool AccountExists(string account) => _store.AccountExists(account);

    /// <summary>
    /// Stores the language the client sent on Auth. A null tag is an omitted tail: the account keeps
    /// the language it already has (English for a new account).
    /// </summary>
    public void RememberLanguage(string account, string? language)
    {
        if (language == null || string.IsNullOrWhiteSpace(account))
            return;
        _store.TrySetLanguage(account, Fineage.Game.L10n.PlayerLocale.Normalize(language));
    }

    public int GetLastServerId(string account) => _store.GetLastServerId(account);

    public bool TrySetLastServerId(string account, int serverId) => _store.TrySetLastServerId(account, serverId);

    public LoginResult<string> Register(string account, string password)
    {
        if (!NameRules.IsAccountName(account))
            return LoginResult<string>.Fail("invalid_name", "Account name must be 3-16 letters or digits.");
        if (PasswordPolicy.ValidateNewPassword(password, account.Trim()) is { } passwordError)
            return LoginResult<string>.Fail(passwordError, "Password was rejected.");

        if (!TryHashPassword(password, out var hash, out var salt, out var iterations, out LoginResult<string>? hashBusy))
            return hashBusy!;

        if (_store.TryAddAccount(account.Trim(), hash, salt, iterations, email: null) != AddAccountStatus.Created)
            return LoginResult<string>.Fail("account_exists", "That account is already registered.");
        if (!_store.TryGetCredential(account, out var cred))
            return LoginResult<string>.Fail("store", "Account was not stored.");
        return LoginResult<string>.Success(cred.AccountName);
    }

    /// <summary>
    /// Landing HTTP register. Username is required. A supplied email is stored in canonical form;
    /// a missing or blank email is stored as null.
    /// </summary>
    public LoginResult<string> RegisterLanding(string? username, string? email, string? password)
    {
        if (LandingAuth.ValidateUsername(username, out string user) is { } userError)
            return LoginResult<string>.Fail(userError, "Username was rejected.");
        if (LandingAuth.ValidateEmail(email, out string mail) is { } mailError)
            return LoginResult<string>.Fail(mailError, "Email was rejected.");
        if (LandingAuth.RegisterPasswordError(password, user, mail) is { } passwordError)
            return LoginResult<string>.Fail(passwordError, "Password was rejected.");

        if (!TryHashPassword(password!, out var hash, out var salt, out var iterations, out LoginResult<string>? busy))
            return busy!;

        string? storedEmail = mail.Length == 0 ? null : mail;
        var status = _store.TryAddAccount(user, hash, salt, iterations, storedEmail);
        return status switch
        {
            AddAccountStatus.Created => LoginResult<string>.Success(user),
            AddAccountStatus.NameTaken => LoginResult<string>.Fail("username_taken", "That username is already registered."),
            AddAccountStatus.EmailTaken => LoginResult<string>.Fail("email_taken", "That email is already registered."),
            _ => LoginResult<string>.Fail("store", "Account was not stored.")
        };
    }

    public LoginResult<string> Login(string account, string password, EndPoint remote) =>
        LoginAsync(account, password, remote).GetAwaiter().GetResult();

    public async Task<LoginResult<string>> LoginAsync(string account, string password, EndPoint remote, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(account))
            return LoginResult<string>.Fail("invalid_credentials", "Unknown account or password.");

        string throttleKey = ResolveAccountThrottleKey(account);
        AuthThrottleVerdict throttle = await _authThrottle
            .EvaluateBeforeAttemptAsync(remote, throttleKey, cancellationToken)
            .ConfigureAwait(false);
        if (throttle == AuthThrottleVerdict.Reject)
            return LoginResult<string>.Fail("rate_limited", "Too many failed logins. Try again later.");

        if (!_kdfBudget.TryAcquire(out KdfBudget.KdfBudgetLease? kdfLease))
            return LoginResult<string>.Fail("server_busy", "Login is temporarily overloaded. Try again.");

        using (kdfLease)
        {
            bool found = _store.TryGetCredential(account, out var cred) ||
                         _store.TryGetCredentialByEmail(account, out cred);
            throttleKey = found ? cred.AccountName : throttleKey;

            string verifyHash = found ? cred.PasswordHash : PasswordHasher.DummyPhc;
            string verifySalt = found ? cred.PasswordSalt : "";
            int verifyIterations = found ? cred.Iterations : 0;
            if (!PasswordHasher.Verify(password, verifyHash, verifySalt, verifyIterations))
            {
                _authThrottle.RegisterFailure(remote, throttleKey);
                return LoginResult<string>.Fail("invalid_credentials", "Unknown account or password.");
            }

            if (!found)
            {
                _authThrottle.RegisterFailure(remote, throttleKey);
                return LoginResult<string>.Fail("invalid_credentials", "Unknown account or password.");
            }

            _authThrottle.RegisterSuccess(remote, cred.AccountName);
            long nowUnixMs = _time.GetUtcNow().ToUnixTimeMilliseconds();
            if (_accountBans.IsAccountLoginBanned(cred.AccountName, nowUnixMs, out string banMessage))
                return LoginResult<string>.Fail("account_banned", banMessage);

            if (PasswordHasher.NeedsRehash(cred.PasswordHash, cred.PasswordSalt, cred.Iterations))
            {
                (string newHash, string newSalt, int newIterations) = PasswordHasher.Hash(password);
                if (!_store.TryUpdateAccountPassword(cred.AccountName, newHash, newSalt, newIterations))
                    _warn($"password rehash failed for account={cred.AccountName}");
            }

            return LoginResult<string>.Success(cred.AccountName);
        }
    }

    bool TryHashPassword(
        string password,
        out string hash,
        out string salt,
        out int iterations,
        out LoginResult<string>? busy)
    {
        hash = salt = "";
        iterations = 0;
        busy = null;
        if (!_kdfBudget.TryAcquire(out KdfBudget.KdfBudgetLease? lease))
        {
            busy = LoginResult<string>.Fail("server_busy", "Login is temporarily overloaded. Try again.");
            return false;
        }

        using (lease)
        {
            (hash, salt, iterations) = PasswordHasher.Hash(password);
            return true;
        }
    }

    /// <summary>Landing HTTP login. The identifier is a username or an email address.</summary>
    public LoginResult<string> LoginLanding(string? usernameOrEmail, string? password, EndPoint remote) =>
        LoginLandingAsync(usernameOrEmail, password, remote).GetAwaiter().GetResult();

    public async Task<LoginResult<string>> LoginLandingAsync(
        string? usernameOrEmail,
        string? password,
        EndPoint remote,
        CancellationToken cancellationToken = default)
    {
        if (LandingAuth.LoginIdError(usernameOrEmail, out string id) is { } idError)
            return LoginResult<string>.Fail(idError, "Username or email was rejected.");
        if (LandingAuth.LoginPasswordError(password) is { } passwordError)
            return LoginResult<string>.Fail(passwordError, "Password was rejected.");
        return await LoginAsync(id, password!, remote, cancellationToken).ConfigureAwait(false);
    }

    string ResolveAccountThrottleKey(string accountInput)
    {
        if (_store.TryGetCredential(accountInput, out var cred))
            return cred.AccountName;
        if (_store.TryGetCredentialByEmail(accountInput, out cred))
            return cred.AccountName;
        return accountInput.Trim().ToLowerInvariant();
    }
}