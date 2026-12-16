using Fineage.Game;

namespace Fineage.Zone.Security;

/// <summary>
/// Explicit admin hierarchy. Ordering is the authorization order: a command that needs
/// <see cref="Gm"/> is also allowed for <see cref="Admin"/>, never the other way around.
/// </summary>
public enum AdminRole
{
    Player = 0,
    Helper = 1,
    Gm = 2,
    Admin = 3
}

/// <summary>Boot-time deployment class. Alias for <see cref="FineageDeployment"/>.</summary>
public enum DeploymentEnvironment
{
    Development = FineageDeployment.Development,
    Production = FineageDeployment.Production
}

/// <summary>
/// Parsed <c>data/admin-characters.json</c> policy. Grants bind to <b>account</b> ids (login names), never
/// character names. Parsing never falls back to a default: a missing / empty / invalid policy denies every
/// account and carries a concrete error for the caller to log or throw.
/// </summary>
public sealed class AdminPolicy
{
    public const string AnyAccount = "*";

    readonly Dictionary<string, AdminRole> _rolesByAccount;

    AdminPolicy(
        FineageDeployment environment,
        Dictionary<string, AdminRole> rolesByAccount,
        string? error)
    {
        Environment = environment;
        _rolesByAccount = rolesByAccount;
        Error = error;
    }

    public FineageDeployment Environment { get; }

    /// <summary>Why the policy is not usable as written. A non-null value means it was applied fail-closed.</summary>
    public string? Error { get; }

    public int ExplicitAccountCount => _rolesByAccount.Count;

    public bool HasWildcard => false;

    public bool WildcardAllowedInProduction => false;

    public AdminRole? WildcardRole => null;

    public AdminRole RoleOf(string? accountId)
    {
        if (string.IsNullOrWhiteSpace(accountId))
            return AdminRole.Player;
        string account = accountId.Trim();
        return _rolesByAccount.TryGetValue(account, out var explicitRole)
            ? explicitRole
            : AdminRole.Player;
    }

    /// <summary>
    /// True for an account written out in the policy at Gm/Admin+. Used for peace-zone attack bypass
    /// (Mobius <c>allowPeaceAttack</c>): a wildcard is not supported.
    /// </summary>
    public bool HasExplicitGmGrant(string? accountId) =>
        !string.IsNullOrWhiteSpace(accountId)
        && _rolesByAccount.TryGetValue(accountId.Trim(), out var role)
        && role >= AdminRole.Gm;

    /// <summary>
    /// Parses the file's <c>accounts</c> list and optional <c>roles</c> map. Legacy <c>names</c> is rejected.
    /// Wildcard <c>*</c> is rejected in every environment.
    /// </summary>
    public static AdminPolicy Parse(
        IEnumerable<string>? accounts,
        IReadOnlyDictionary<string, string>? rolesByAccount,
        FineageDeployment environment,
        IEnumerable<string>? legacyNames,
        string policySourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policySourcePath);

        var roles = new Dictionary<string, AdminRole>(StringComparer.OrdinalIgnoreCase);
        var errors = new List<string>();

        if (legacyNames != null)
        {
            foreach (string raw in legacyNames)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                errors.Add("legacy field \"names\" is not supported; use \"accounts\" with login account ids");
                break;
            }
        }

        if (accounts != null)
        {
            foreach (string raw in accounts)
            {
                if (string.IsNullOrWhiteSpace(raw))
                    continue;
                string account = raw.Trim();
                if (account == AnyAccount)
                {
                    errors.Add($"{AnyAccount} is not allowed; list explicit account ids");
                    continue;
                }

                if (!roles.TryAdd(account, AdminRole.Admin))
                    errors.Add($"duplicate account grant for '{account}'");
            }
        }

        if (rolesByAccount != null)
        {
            int roleIndex = 0;
            foreach (var pair in rolesByAccount)
            {
                if (pair.Key == null || string.IsNullOrWhiteSpace(pair.Key))
                {
                    throw new InvalidOperationException(
                        $"allowlist rejected path={policySourcePath} error=\"roles entry {roleIndex} has null or empty account key\"");
                }

                string account = pair.Key.Trim();
                roleIndex++;

                if (!TryParseRole(pair.Value, out AdminRole role))
                {
                    roles.Remove(account);
                    errors.Add($"unknown role '{pair.Value}' for account '{account}'");
                    continue;
                }

                if (account == AnyAccount)
                {
                    roles.Remove(account);
                    errors.Add($"{AnyAccount} is not allowed; list explicit account ids");
                    continue;
                }

                if (roles.ContainsKey(account))
                    errors.Add($"duplicate account grant for '{account}'");
                else
                    roles[account] = role;
            }
        }

        if (roles.Count == 0 && errors.Count == 0)
            errors.Add("no explicit account grants");

        return new AdminPolicy(
            environment,
            roles,
            errors.Count == 0 ? null : string.Join("; ", errors));
    }

    public static bool TryParseRole(string? text, out AdminRole role)
    {
        role = AdminRole.Player;
        if (string.IsNullOrWhiteSpace(text))
            return false;
        switch (text.Trim().ToLowerInvariant())
        {
            case "player":
                role = AdminRole.Player;
                return true;
            case "helper":
                role = AdminRole.Helper;
                return true;
            case "gm":
            case "game-master":
            case "gamemaster":
                role = AdminRole.Gm;
                return true;
            case "admin":
            case "administrator":
                role = AdminRole.Admin;
                return true;
            default:
                return false;
        }
    }

    /// <summary>Reads <c>FINEAGE_ENV</c> only. Missing or blank values throw.</summary>
    public static FineageDeployment ResolveEnvironment() => FineageEnvironment.Resolve();

    /// <summary>Overload for tests that still pass <see cref="DeploymentEnvironment"/>.</summary>
    public static AdminPolicy Parse(
        IEnumerable<string>? accounts,
        IReadOnlyDictionary<string, string>? rolesByAccount,
        DeploymentEnvironment environment,
        IEnumerable<string>? legacyNames,
        string policySourcePath) =>
        Parse(accounts, rolesByAccount, (FineageDeployment)environment, legacyNames, policySourcePath);

    /// <summary>Admin gate off at boot when no allowlist file is present (not used for enabled loads).</summary>
    internal static AdminPolicy DisabledWithoutAllowlist(FineageDeployment environment) =>
        new(environment, new Dictionary<string, AdminRole>(StringComparer.OrdinalIgnoreCase), null);
}