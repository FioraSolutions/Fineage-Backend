using System.Net;
using System.Text.RegularExpressions;
using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Game.Punishment;
using Fineage.Net.Host;
using Fineage.Protocol;

namespace Fineage.Login;

public sealed partial class LoginService
{
    readonly IAccountStore _store;
    readonly IHandoffStore _handoff;
    readonly GameData _game;
    readonly TimeProvider _time;
    readonly int _deleteAfterDays;
    readonly CharacterCreateOptions _create;
    readonly Action<string> _warn;
    readonly ClassCatalog _classes;
    readonly IReadOnlySet<int> _allowedClasses;
    readonly IReadOnlySet<int> _allowedRaces;
    readonly AuthThrottlePolicy _authThrottle;
    readonly KdfBudget _kdfBudget;
    readonly AccountBanGate _accountBans;
    readonly EconomyLedger? _ledger;
    readonly LedgerTxSequence? _ledgerIds;
    readonly DeviceTokenPolicy _deviceTokens;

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
        _deviceTokens = auth.DeviceTokens;
        _accountBans = accountBans ?? throw new ArgumentNullException(nameof(accountBans));
        _game = game ?? GameData.LoadDefault();
        _deleteAfterDays = deleteAfterDays ?? CharacterRules.DefaultDeleteAfterDays;
        if (_deleteAfterDays < 0)
            throw new ArgumentOutOfRangeException(nameof(deleteAfterDays));
        _create = create ?? CharacterCreateOptions.Default;
        _warn = warn ?? (message => Console.WriteLine("[LOGIN] warning: " + message));
        _classes = _game.Classes ?? throw new InvalidOperationException("Class templates were not loaded.");
        _allowedClasses = _create.AllowedClasses ?? _classes.BaseClassIdSet;
        _allowedRaces = _create.AllowedRaces ?? _classes.BaseRaceSet;
        if (ledger != null ^ ledgerIds != null)
            throw new ArgumentException("Login ledger requires both EconomyLedger and LedgerTxSequence.");
        _ledger = ledger;
        _ledgerIds = ledgerIds;
        _classes.EnsureCreatable(_allowedClasses);
        foreach (int race in _allowedRaces)
        {
            if (!_classes.BaseRaceSet.Contains(race))
                throw new InvalidDataException($"Race {race} is not a creatable race.");
        }

        EnsurePlaytestTemplates();
    }

    /// <summary>
    /// The nine Interlude starters must exist even when an allow-list is narrower.
    /// A missing template or starter kit is a datapack error, not a silent Human-only create.
    /// </summary>
    void EnsurePlaytestTemplates()
    {
        foreach (var (classId, race) in CharacterCreateOptions.PlaytestStarters)
        {
            if (!_classes.TryGet(classId, out var template) || template == null || !template.IsBase || template.Race != race)
                throw new InvalidDataException($"Interlude starter class {classId} (race {race}) is missing from the datapack.");
            if (template.Spawns.Count == 0 || template.MaxHp <= 0 || template.MaxMp <= 0)
                throw new InvalidDataException($"Interlude starter class {classId} has no level-1 stats or creation point.");
            // ForClass throws naming the class id and datapack path when the kit is missing.
            _ = _game.StarterKits.ForClass(classId);
        }
    }

    /// <summary>Class ids this service will create. Defaults to every datapack base class.</summary>
    public IReadOnlySet<int> CreatableClassIds => _allowedClasses;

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