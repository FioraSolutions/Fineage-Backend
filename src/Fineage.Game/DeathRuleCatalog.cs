using System.Text.Json;

namespace Fineage.Game;

/// <summary>
/// aCis Interlude C6 death rules: exp-bar share lost on death
/// (<c>L2PcInstance.deathPenalty</c> tier percents 7 / 4 / 2), Death Penalty roll chance
/// (<c>Config.DEATH_PENALTY_CHANCE</c>), and village revive restore fractions
/// (<c>Creature.doRevive</c> / respawn restore config).
/// </summary>
public sealed class DeathRuleCatalog
{
    public const string FileName = "xp-percent-lost.json";

    /// <summary>aCis <c>players.properties DeathPenaltyChance</c> default.</summary>
    public const int DefaultDeathPenaltyChance = 20;

    /// <summary>aCis Death Penalty buff ceiling (<c>_deathPenaltyBuffLevel</c>).</summary>
    public const int MaxDeathPenaltyLevel = 15;

    /// <summary>Reference deployment respawn HP fraction (<c>RespawnRestoreHP</c>).</summary>
    public const double DefaultRespawnRestoreHp = 0.65;

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    DeathRuleCatalog(int deathPenaltyChance, double respawnRestoreHp, double respawnRestoreMp)
    {
        DeathPenaltyChance = Math.Clamp(deathPenaltyChance, 0, 100);
        RespawnRestoreHp = Math.Clamp(respawnRestoreHp, 0d, 1d);
        RespawnRestoreMp = Math.Clamp(respawnRestoreMp, 0d, 1d);
    }

    /// <summary>Chance in percent that a death raises Death Penalty by one level.</summary>
    public int DeathPenaltyChance { get; }

    /// <summary>Fraction of max HP a plain revive restores.</summary>
    public double RespawnRestoreHp { get; }

    /// <summary>Fraction of max MP a plain revive restores (Fineage reference: 0).</summary>
    public double RespawnRestoreMp { get; }

    /// <summary>
    /// aCis <c>deathPenalty</c> base percent for <paramref name="level"/> before festival / war / siege / karma modifiers.
    /// </summary>
    public double PercentForLevel(int level)
    {
        if (level < 1)
            level = 1;
        return AcisDeathExpDefaults.BasePercentForLevel(level);
    }

    /// <summary>
    /// Exp removed for dying at <paramref name="level"/> with optional <paramref name="multiplier"/> on the percent.
    /// </summary>
    public long ExpLost(int level, long levelBarExp, double multiplier = 1d)
    {
        if (levelBarExp <= 0)
            return 0;
        double percent = PercentForLevel(level) * Math.Max(0d, multiplier);
        return (long)Math.Round(levelBarExp * percent / 100d);
    }

    public static DeathRuleCatalog LoadDefault()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "data", FileName);
        if (!File.Exists(path))
        {
            throw new FileNotFoundException(
                $"Death rule data missing: expected `{path}` ({FileName}). Deploy data or run scripts/gen_xp_percent_lost.py.");
        }

        return Load(path);
    }

    public static DeathRuleCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        return Parse(stream);
    }

    internal static DeathRuleCatalog Parse(Stream stream)
    {
        var file = JsonSerializer.Deserialize<FileShape>(stream, JsonOptions)
                   ?? throw new InvalidDataException($"{FileName}: empty document.");
        if (file.Schema is not (null or "acis-death-exp-c6"))
        {
            throw new InvalidDataException(
                $"{FileName}: unsupported or missing schema (expected \"acis-death-exp-c6\", got \"{file.Schema ?? "(null)"}\").");
        }

        ValidateOptionalPerLevel(file.PerLevel);
        return new DeathRuleCatalog(
            file.DeathPenaltyChance ?? DefaultDeathPenaltyChance,
            file.RespawnRestoreHp ?? DefaultRespawnRestoreHp,
            file.RespawnRestoreMp ?? 0d);
    }

    static void ValidateOptionalPerLevel(Dictionary<string, double>? perLevel)
    {
        if (perLevel is not { Count: > 0 })
            return;
        foreach (var (key, value) in perLevel)
        {
            if (!int.TryParse(key, out int level))
                throw new InvalidDataException($"{FileName}: perLevel key `{key}` is not an integer level.");
            double expected = AcisDeathExpDefaults.BasePercentForLevel(level);
            if (Math.Abs(value - expected) > 0.000_1d)
            {
                throw new InvalidDataException(
                    $"{FileName}: perLevel[{level}]={value} does not match aCis tier percent {expected}.");
            }
        }
    }

    /// <summary>Catalog with a forced penalty chance and respawn shares (tests / fixtures).</summary>
    public static DeathRuleCatalog WithFixedPenalty(int chance, double respawnHp, double respawnMp) =>
        new(chance, respawnHp, respawnMp);

    sealed class FileShape
    {
        public string? Schema { get; set; }
        public Dictionary<string, double>? PerLevel { get; set; }
        public int? DeathPenaltyChance { get; set; }
        public double? RespawnRestoreHp { get; set; }
        public double? RespawnRestoreMp { get; set; }
    }
}