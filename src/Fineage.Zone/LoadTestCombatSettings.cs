using Fineage.Game;

namespace Fineage.Zone;

/// <summary>
/// Per-world load-test combat configuration: when enabled, load-test accounts entering the world receive a
/// Warlord combat profile (pole, AoE skills) so perf scenarios exercise real melee/skill/death/drop fan-out
/// (#951). One instance per world, built once by the host (<see cref="FromEnvironment"/> in production, an
/// explicit instance in tests) — never read from the process environment on the hot path, so parallel test
/// worlds cannot flip each other's gate.
/// </summary>
public sealed class LoadTestCombatSettings
{
    public const string EnvVar = "FINEAGE_ZONE_LOADTEST_COMBAT";
    public const string AccountPrefixVar = "FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX";

    /// <summary>Interlude Warlord (Human Fighter → Warrior → Warlord). 48 is Tyrant and learns no pole AoE.</summary>
    public const int WarlordClassId = 3;
    public const int CombatLevel = 77;
    public const int PolearmItemId = 16; // Great Spear

    /// <summary>Whirlwind (36) and Thunder Storm (48): the pole AoE rotation the perf scenarios cast.</summary>
    public static readonly IReadOnlyList<int> RequiredSkillIds = [36, 48];

    /// <summary>
    /// Adena the profile grants when the bag has none. A levelled load bot must be able to pay a gatekeeper fee,
    /// buy from a shop and post a trade, or every economy flow is refused for funds and the run measures refusal
    /// paths instead of the pipeline. Matches what a real character of this level carries, not a blank purse.
    /// </summary>
    public const int StartingAdena = 10_000_000;

    /// <summary>No load-test profile and no load-test teleport: the production default.</summary>
    public static readonly LoadTestCombatSettings Disabled = new(enabled: false, teleportEnabled: false, accountPrefix: null);

    /// <summary>
    /// <c>FINEAGE_ZONE_LOADTEST_TELEPORT=1</c> lets load-test accounts (and only those) send
    /// <c>TeleportToLocation</c> so harness flows can stand at a hub, a manor or an arena corner.
    /// Off by default; every other session still gets <c>unknown_opcode</c>.
    /// </summary>
    public const string TeleportEnvVar = "FINEAGE_ZONE_LOADTEST_TELEPORT";

    public LoadTestCombatSettings(bool enabled, bool teleportEnabled, string? accountPrefix)
    {
        Enabled = enabled;
        TeleportEnabled = teleportEnabled;
        AccountPrefix = string.IsNullOrWhiteSpace(accountPrefix) ? null : accountPrefix.Trim();
    }

    public bool Enabled { get; }

    public bool TeleportEnabled { get; }

    /// <summary>Account-name prefix that marks a load-test bot (<c>loadbot*</c> in the soak matrix); null matches nobody.</summary>
    public string? AccountPrefix { get; }

    public bool AppliesToAccount(string? account) => Enabled && IsLoadTestAccount(account);

    public bool AllowsTeleport(string? account) => TeleportEnabled && IsLoadTestAccount(account);

    /// <summary>
    /// Harnesses that set <see cref="AccountPrefixVar"/> open many TCP connections from one loopback address.
    /// Zone raises admission caps whenever that prefix is configured (combat profile optional); Login also
    /// requires <c>FINEAGE_LOGIN_LOADTEST_PASSWORD</c>.
    /// </summary>
    public bool RequiresHighTcpConnectionFanout => AccountPrefix is { Length: > 0 } || Enabled;

    bool IsLoadTestAccount(string? account) =>
        !string.IsNullOrWhiteSpace(account)
        && AccountPrefix is { Length: > 0 } prefix
        && account.StartsWith(prefix, StringComparison.Ordinal);

    /// <summary>Production host wiring: the one place the env vars are read, at world construction.</summary>
    public static LoadTestCombatSettings FromEnvironment() => new(
        ZoneAdminPolicy.IsEnabled(Environment.GetEnvironmentVariable(EnvVar)),
        ZoneAdminPolicy.IsEnabled(Environment.GetEnvironmentVariable(TeleportEnvVar)),
        Environment.GetEnvironmentVariable(AccountPrefixVar));

    /// <summary>Throws when load-test env flags are set on a production deployment.</summary>
    public static void RefuseIfMisconfiguredForProduction()
    {
        FineageEnvironment.RefuseProductionLoadTest(
            (EnvVar, ZoneAdminPolicy.IsEnabled(Environment.GetEnvironmentVariable(EnvVar))),
            (TeleportEnvVar, ZoneAdminPolicy.IsEnabled(Environment.GetEnvironmentVariable(TeleportEnvVar))),
            (AccountPrefixVar, !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(AccountPrefixVar))));
    }
}
