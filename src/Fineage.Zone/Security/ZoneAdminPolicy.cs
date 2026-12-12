using System.Text.Json;
using Fineage.Game;
using Fineage.Zone.Security;

namespace Fineage.Zone;

/// <summary>
/// Per-world admin gate: the <c>FINEAGE_ZONE_ADMIN</c> env flag plus the parsed
/// <c>data/admin-characters.json</c> allowlist (<see cref="AdminPolicy"/>).
///
/// This replaces the process-static <c>ZoneAdmin</c> (and its <c>SetPolicyForTest</c> mutator):
/// the policy is loaded once, at boot, through the same path production uses, and handed to the
/// world through its constructor. Two worlds in one process therefore carry independent policies —
/// a test can no longer widen another world's (or production's) admin surface by mutating a global.
///
/// A missing data directory, a missing allowlist file, or unreadable/invalid contents fail closed:
/// the concrete error (with the config path) is logged and every character resolves to Player.
/// There is no default name and no silent fallback.
/// </summary>
public sealed class ZoneAdminPolicy
{
    public const string EnvVar = "FINEAGE_ZONE_ADMIN";
    public const string CharactersFileName = "admin-characters.json";
    public const string AnyCharacter = AdminPolicy.AnyCharacter;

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

    public DeploymentEnvironment Environment => _policy.Environment;

    /// <summary>Where the allowlist was loaded from (or why none was).</summary>
    public string LoadedFrom => _loadedFrom;

    /// <summary>Resolved role for a character. Disabled admin env or no policy entry means Player.</summary>
    public AdminRole RoleOf(string? characterName)
    {
        if (!_enabled || string.IsNullOrWhiteSpace(characterName))
            return AdminRole.Player;
        return _policy.RoleOf(characterName);
    }

    /// <summary>Admin role (the top of the hierarchy).</summary>
    public bool IsAdminCharacter(string? characterName) => RoleOf(characterName) >= AdminRole.Admin;

    /// <summary>GM or Admin. Used for server-authoritative gameplay bypasses (jail guard, unstuck).</summary>
    public bool IsGmCharacter(string? characterName) => RoleOf(characterName) >= AdminRole.Gm;

    /// <summary>
    /// Mobius <c>AccessLevel.allowPeaceAttack</c>. An explicit Gm/Admin grant opens it; a development
    /// wildcard deliberately does not.
    /// </summary>
    public bool AllowPeaceAttack(string? characterName)
    {
        if (!_enabled || string.IsNullOrWhiteSpace(characterName))
            return false;
        return _policy.HasExplicitName(characterName) && RoleOf(characterName) >= AdminRole.Gm;
    }

    /// <summary>True when admin commands are on and the active policy grants a wildcard role to every character.</summary>
    public bool GrantsEveryCharacter => _enabled && _policy.HasWildcard;

    /// <summary>The wildcard role every character gets, or null when the policy lists characters explicitly.</summary>
    public AdminRole? EveryCharacterRole => GrantsEveryCharacter ? _policy.WildcardRole : null;

    /// <summary>Concrete description for boot logs and the status endpoint; never contains a secret.</summary>
    public string DescribePolicy()
    {
        AdminPolicy policy = _policy;
        return $"enabled={_enabled} environment={policy.Environment} explicit={policy.ExplicitNameCount} wildcard={policy.HasWildcard}"
            + $" allowWildcardInProduction={policy.WildcardAllowedInProduction}"
            + (policy.Error == null ? "" : $" error=\"{policy.Error}\"")
            + $" file=\"{_loadedFrom}\"";
    }

    /// <summary>
    /// The production boot path: read the env gate, resolve the environment, then load and parse
    /// <c>data/admin-characters.json</c> from the data directory. A missing/unreadable/rejected
    /// allowlist logs a concrete error naming the path and fails closed (nobody is admin).
    /// </summary>
    public static ZoneAdminPolicy LoadFromEnvironment(
        string? adminEnvText = null,
        DeploymentEnvironment? environment = null,
        string? dataDir = null)
    {
        bool enabled = IsEnabled(adminEnvText ?? global::System.Environment.GetEnvironmentVariable(EnvVar));
        DeploymentEnvironment env = environment ?? AdminPolicy.ResolveEnvironment();
        string? resolvedDataDir = dataDir
            ?? GameData.FindDataDirectory(AppContext.BaseDirectory)
            ?? GameData.FindDataDirectory(Directory.GetCurrentDirectory());
        if (resolvedDataDir == null)
        {
            const string error = "data directory not found; admin commands are disabled";
            ZoneLog.Error($"[admin] {CharactersFileName}: {error}");
            return new ZoneAdminPolicy(enabled, AdminPolicy.Parse([], null, env), $"<{error}>");
        }

        string path = Path.Combine(resolvedDataDir, CharactersFileName);
        if (!File.Exists(path))
        {
            ZoneLog.Error($"[admin] allowlist file is missing path={path}; admin commands are disabled");
            return new ZoneAdminPolicy(enabled, AdminPolicy.Parse([], null, env), path);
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
            ZoneLog.Error($"[admin] allowlist is unreadable path={path} error={ex.GetType().Name}: {ex.Message}");
            return new ZoneAdminPolicy(enabled, AdminPolicy.Parse([], null, env), path);
        }

        AdminPolicy parsed = AdminPolicy.Parse(dto?.Names, dto?.Roles, env, dto?.AllowWildcardInProduction ?? false);
        if (parsed.Error != null)
            ZoneLog.Error($"[admin] allowlist rejected path={path} error=\"{parsed.Error}\"; denied characters are Player");
        return new ZoneAdminPolicy(enabled, parsed, path);
    }

    /// <summary>
    /// Builds a gate from explicit grants — the same <see cref="AdminPolicy.Parse"/> production applies to
    /// the file, minus the file. Tests construct their world's gate with their own names/roles here instead
    /// of mutating process state after the world exists.
    /// </summary>
    public static ZoneAdminPolicy FromGrants(
        IEnumerable<string>? names,
        IReadOnlyDictionary<string, string>? roles = null,
        DeploymentEnvironment environment = DeploymentEnvironment.Development,
        bool enabled = true)
    {
        AdminPolicy parsed = AdminPolicy.Parse(names, roles, environment);
        if (parsed.Error != null)
            ZoneLog.Error($"[admin] explicit allowlist rejected error=\"{parsed.Error}\"; denied characters are Player");
        return new ZoneAdminPolicy(enabled, parsed, "<explicit>");
    }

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
        public List<string>? Names { get; set; }
        public Dictionary<string, string>? Roles { get; set; }

        /// <summary>Explicit opt-in: accept <c>*</c> even when the deployment environment is production.</summary>
        public bool? AllowWildcardInProduction { get; set; }
    }
}
