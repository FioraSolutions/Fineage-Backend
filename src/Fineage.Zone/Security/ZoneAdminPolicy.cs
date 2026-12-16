using System.Text.Json;
using Fineage.Game;
using Fineage.Zone.Security;
using Fineage.Zone.World;

namespace Fineage.Zone;

/// <summary>
/// Per-world admin gate: the <c>FINEAGE_ZONE_ADMIN</c> env flag plus the parsed
/// <c>data/admin-characters.json</c> allowlist (<see cref="AdminPolicy"/>).
/// Grants are keyed by login account id, not character name.
/// </summary>
public sealed class ZoneAdminPolicy
{
    public const string EnvVar = "FINEAGE_ZONE_ADMIN";
    public const string CharactersFileName = "admin-characters.json";
    public const string AnyAccount = AdminPolicy.AnyAccount;

    readonly bool _enabled;
    readonly AdminPolicy _policy;
    readonly string _loadedFrom;

    ZoneAdminPolicy(bool enabled, AdminPolicy policy, string loadedFrom)
    {
        _enabled = enabled;
        _policy = policy;
        _loadedFrom = loadedFrom;
    }

    /// <summary><c>FINEAGE_ZONE_ADMIN</c> must be on for any admin role to resolve.</summary>
    public bool Enabled => _enabled;

    public FineageDeployment Environment => _policy.Environment;

    /// <summary>Where the allowlist was loaded from (or why none was).</summary>
    public string LoadedFrom => _loadedFrom;

    /// <summary>Resolved role for a login account. Disabled admin env or no policy entry means Player.</summary>
    public AdminRole RoleOf(string? accountId)
    {
        if (!_enabled || string.IsNullOrWhiteSpace(accountId))
            return AdminRole.Player;
        return _policy.RoleOf(accountId);
    }

    public AdminRole RoleOf(ZoneSession session) => RoleOf(session.Account);

    internal AdminRole RoleOf(ZoneEntity player) =>
        player.Session == null ? AdminRole.Player : RoleOf(player.Session.Account);

    /// <summary>Admin role (the top of the hierarchy).</summary>
    public bool IsAdminAccount(string? accountId) => RoleOf(accountId) >= AdminRole.Admin;

    public bool IsAdminAccount(ZoneSession session) => IsAdminAccount(session.Account);

    internal bool IsAdminAccount(ZoneEntity player) =>
        player.Session != null && IsAdminAccount(player.Session.Account);

    /// <summary>GM or Admin. Used for server-authoritative gameplay bypasses (jail guard, unstuck).</summary>
    public bool IsGmAccount(string? accountId) => RoleOf(accountId) >= AdminRole.Gm;

    public bool IsGmAccount(ZoneSession session) => IsGmAccount(session.Account);

    internal bool IsGmAccount(ZoneEntity player) =>
        player.Session != null && IsGmAccount(player.Session.Account);

    /// <summary>Mobius <c>AccessLevel.allowPeaceAttack</c>. Requires an explicit Gm/Admin account grant.</summary>
    public bool AllowPeaceAttack(string? accountId)
    {
        if (!_enabled || string.IsNullOrWhiteSpace(accountId))
            return false;
        return _policy.HasExplicitGmGrant(accountId) && RoleOf(accountId) >= AdminRole.Gm;
    }

    internal bool AllowPeaceAttack(ZoneEntity player) =>
        player.Session != null && AllowPeaceAttack(player.Session.Account);

    public bool GrantsEveryCharacter => false;

    public AdminRole? EveryCharacterRole => null;

    /// <summary>Concrete description for boot logs and the status endpoint; never contains a secret.</summary>
    public string DescribePolicy()
    {
        AdminPolicy policy = _policy;
        return $"enabled={_enabled} environment={policy.Environment} explicit={policy.ExplicitAccountCount} wildcard=False"
            + (policy.Error == null ? "" : $" error=\"{policy.Error}\"")
            + $" file=\"{_loadedFrom}\"";
    }

    /// <summary>Loads the allowlist and reads whether the admin gate is on from <see cref="EnvVar"/>.</summary>
    public static ZoneAdminPolicy LoadFromProcessEnvironment(FineageDeployment environment, string dataDir) =>
        LoadFromEnvironment(environment, dataDir, global::System.Environment.GetEnvironmentVariable(EnvVar));

    /// <summary>
    /// Parses <c>admin-characters.json</c> under <paramref name="dataDir"/> with an explicit admin-env text
    /// (use <see cref="LoadFromProcessEnvironment"/> at the composition root). Rejected allowlists throw;
    /// missing/unreadable allowlists throw when the admin gate is enabled.
    /// </summary>
    public static ZoneAdminPolicy LoadFromEnvironment(
        FineageDeployment environment,
        string dataDir,
        string? adminEnvText)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(dataDir);

        bool enabled = IsEnabled(adminEnvText);
        FineageDeployment env = environment;

        string path = Path.Combine(dataDir, CharactersFileName);
        if (!File.Exists(path))
        {
            if (enabled)
                throw new InvalidOperationException($"allowlist rejected path={path} error=\"allowlist file is missing\"");
            return new ZoneAdminPolicy(false, AdminPolicy.DisabledWithoutAllowlist(env), path);
        }

        FileDto? dto;
        try
        {
            dto = JsonSerializer.Deserialize<FileDto>(
                File.ReadAllText(path),
                new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    PropertyNameCaseInsensitive = true,
                    ReadCommentHandling = JsonCommentHandling.Skip,
                    AllowTrailingCommas = true
                });
        }
        catch (Exception ex)
        {
            if (enabled)
            {
                throw new InvalidOperationException(
                    $"allowlist rejected path={path} error=\"allowlist is unreadable ({ex.GetType().Name}: {ex.Message})\"");
            }

            ZoneLog.Error($"[admin] allowlist is unreadable path={path} error={ex.GetType().Name}: {ex.Message}; admin gate is off");
            return new ZoneAdminPolicy(false, AdminPolicy.DisabledWithoutAllowlist(env), path);
        }

        if (dto is null)
            throw new InvalidOperationException($"allowlist rejected path={path} error=\"file deserialized to null\"");

        if (dto.AllowWildcardInProduction != null)
        {
            throw new InvalidOperationException(
                $"allowlist rejected path={path} error=\"allowWildcardInProduction is not supported\"");
        }

        AdminPolicy parsed = AdminPolicy.Parse(dto.Accounts, dto.Roles, env, dto.Names, path);
        if (parsed.Error != null)
        {
            throw new InvalidOperationException($"allowlist rejected path={path} error=\"{parsed.Error}\"");
        }

        return new ZoneAdminPolicy(enabled, parsed, path);
    }

    /// <summary>Overload for tests passing <see cref="DeploymentEnvironment"/>.</summary>
    public static ZoneAdminPolicy LoadFromProcessEnvironment(DeploymentEnvironment environment, string dataDir) =>
        LoadFromProcessEnvironment((FineageDeployment)environment, dataDir);

    public static ZoneAdminPolicy LoadFromEnvironment(
        DeploymentEnvironment environment,
        string dataDir,
        string? adminEnvText) =>
        LoadFromEnvironment((FineageDeployment)environment, dataDir, adminEnvText);

    /// <summary>Builds a gate from explicit account grants (tests and tools pass a concrete <paramref name="policySourcePath"/>).</summary>
    public static ZoneAdminPolicy FromGrants(
        IEnumerable<string>? accountIds,
        IReadOnlyDictionary<string, string>? roles,
        FineageDeployment environment,
        bool enabled,
        string policySourcePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(policySourcePath);

        AdminPolicy parsed = AdminPolicy.Parse(accountIds, roles, environment, null, policySourcePath);
        if (parsed.Error != null)
        {
            throw new InvalidOperationException(
                $"allowlist rejected path={policySourcePath} error=\"{parsed.Error}\"");
        }

        return new ZoneAdminPolicy(enabled, parsed, policySourcePath);
    }

    public static ZoneAdminPolicy FromGrants(
        IEnumerable<string>? accountIds,
        IReadOnlyDictionary<string, string>? roles,
        DeploymentEnvironment environment,
        bool enabled,
        string policySourcePath) =>
        FromGrants(accountIds, roles, (FineageDeployment)environment, enabled, policySourcePath);

    public static bool IsEnabled(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var token = text.Trim();
        return token == "1"
            || token.Equals("true", StringComparison.OrdinalIgnoreCase)
            || token.Equals("yes", StringComparison.OrdinalIgnoreCase);
    }

    sealed class FileDto
    {
        /// <summary>Legacy character-name list; rejected at parse time.</summary>
        public List<string>? Names { get; set; }

        /// <summary>Login account ids that receive the legacy admin role.</summary>
        public List<string>? Accounts { get; set; }

        public Dictionary<string, string>? Roles { get; set; }

        public bool? AllowWildcardInProduction { get; set; }
    }
}