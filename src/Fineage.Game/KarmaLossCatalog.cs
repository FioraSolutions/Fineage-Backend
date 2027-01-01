using System.Text.Json;

namespace Fineage.Game;

/// <summary>
/// Level multipliers for aCis <c>Formulas.karmaMods</c> / Mobius <c>karmaLoss.xml</c> (same Interlude table).
/// </summary>
public sealed class KarmaLossCatalog
{
    public const string FileName = "karma-loss.json";
    public const int LevelCount = 80;

    static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    readonly double[] _modifierByLevel;

    KarmaLossCatalog(double[] modifierByLevel)
    {
        if (modifierByLevel.Length != LevelCount)
            throw new ArgumentException($"Expected {LevelCount} karma-loss rows.", nameof(modifierByLevel));
        _modifierByLevel = modifierByLevel;
    }

    /// <summary>
    /// Mobius <c>KarmaLossData.getMultiplier(level)</c>: table row for 1..80, else <c>1.0</c>.
    /// </summary>
    public double ModifierForLevel(int level) =>
        level is >= 1 and <= LevelCount ? _modifierByLevel[level - 1] : 1d;

    public static KarmaLossCatalog LoadDefault()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "data", FileName);
        if (!File.Exists(path))
            throw new FileNotFoundException($"Mobius CT0 karma loss table is required at data/{FileName}.", path);
        return Load(path);
    }

    public static KarmaLossCatalog Load(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        using var stream = File.OpenRead(path);
        return Parse(stream);
    }

    public static KarmaLossCatalog Parse(Stream stream)
    {
        var file = JsonSerializer.Deserialize<FileShape>(stream, JsonOptions)
                   ?? throw new InvalidDataException($"{FileName}: empty document.");
        var rows = file.PerLevel ?? throw new InvalidDataException($"{FileName}: missing perLevel.");
        if (rows.Count != LevelCount)
            throw new InvalidDataException($"{FileName}: expected {LevelCount} levels, found {rows.Count}.");
        var modifiers = new double[LevelCount];
        for (int level = 1; level <= LevelCount; level++)
        {
            string key = level.ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (!rows.TryGetValue(key, out double value) || value <= 0)
                throw new InvalidDataException($"{FileName}: missing or invalid multiplier for level {level}.");
            modifiers[level - 1] = value;
        }

        return new KarmaLossCatalog(modifiers);
    }

    sealed class FileShape
    {
        public Dictionary<string, double>? PerLevel { get; set; }
    }
}