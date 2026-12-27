using System.Text.Json;

namespace Fineage.Game;

/// <summary>
/// Mobius CT0 Interlude <c>karmaLoss.xml</c> level multipliers for <c>Formulas.calculateKarmaLost</c>.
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

    static readonly double[] Modifiers =
    [
        0.772184315, 2.069377971, 2.315085083, 2.467800843, 2.514219611, 2.510075822, 2.532083418, 2.473028945, 2.377178509, 2.285526643,
        2.654635163, 2.963434737, 3.266100461, 3.561112664, 3.847320291, 4.123878064, 4.390194136, 4.645886341, 4.890745518, 5.124704707,
        6.97914069, 7.270620642, 7.548951721, 7.81438302, 8.067235867, 8.307889422, 8.536768399, 8.754332624, 8.961068152, 9.157479758,
        11.41901707, 11.64989746, 11.87007991, 12.08015809, 12.28072687, 12.47237891, 12.65570177, 12.83127553, 12.99967093, 13.16144786,
        15.6563607, 15.84513182, 16.02782135, 16.20501182, 16.37727218, 16.54515749, 16.70920885, 16.86995336, 17.02790439, 17.18356182,
        19.85792061, 20.04235517, 20.22556446, 20.40806338, 20.59035551, 20.77293378, 20.95628115, 21.1408714, 21.3271699, 21.51563446,
        24.3895427, 24.61486587, 24.84389213, 25.07711247, 25.31501442, 25.55808296, 25.80680152, 26.06165297, 26.32312062, 26.59168923,
        29.73700169, 30.05608089, 30.38439021, 30.72248074, 31.07091037, 31.43024494, 31.80105928, 32.18393847, 32.57947894, 32.98828968
    ];

    /// <summary>Pinned Mobius CT0 Interlude table (for unit tests without I/O).</summary>
    public static KarmaLossCatalog MobiusCt0Interlude { get; } = new(Modifiers);

    sealed class FileShape
    {
        public Dictionary<string, double>? PerLevel { get; set; }
    }
}