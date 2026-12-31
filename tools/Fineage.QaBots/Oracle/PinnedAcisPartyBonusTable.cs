using System.Globalization;
using System.Text.RegularExpressions;

namespace Fineage.QaBots.Oracle;

/// <summary>
/// Reads aCis <c>BONUS_EXP_SP</c> from pinned <c>ref/acis-382-stable/java/group/Party.java</c> (party bonus follow-up after #1609).
/// </summary>
public static class PinnedAcisPartyBonusTable
{
    public const string RelativePartyJava = "ref/acis-382-stable/java/group/Party.java";

    static volatile double[]? _bonusExpSp;

    public static IReadOnlyList<double> BonusExpSp(string repoRoot)
    {
        if (_bonusExpSp != null)
            return _bonusExpSp;

        string path = Path.Combine(repoRoot, RelativePartyJava);
        if (!File.Exists(path))
            throw new InvalidOperationException($"Pinned aCis Party.java missing: {path}");

        string text = File.ReadAllText(path);
        var match = Regex.Match(
            text,
            @"private\s+static\s+final\s+double\[\]\s+BONUS_EXP_SP\s*=\s*\{([^}]+)\}",
            RegexOptions.Singleline);
        if (!match.Success)
            throw new InvalidOperationException($"BONUS_EXP_SP not found in {path}");

        var values = new List<double>();
        foreach (Match number in Regex.Matches(match.Groups[1].Value, @"\d+(?:\.\d+)?"))
        {
            if (double.TryParse(number.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double v))
                values.Add(v);
        }

        if (values.Count != 10)
            throw new InvalidOperationException($"Expected 10 BONUS_EXP_SP entries in {path}, got {values.Count}.");

        _bonusExpSp = values.ToArray();
        return _bonusExpSp;
    }

    /// <summary>aCis <c>Party.distributeXpAndSp</c>: <c>BONUS_EXP_SP[Math.min(validMembers.size(), 9)]</c>.</summary>
    public static double PartyRateForValidMemberCount(int validMemberCount, string repoRoot)
    {
        if (validMemberCount < 1)
            throw new ArgumentOutOfRangeException(nameof(validMemberCount));

        IReadOnlyList<double> table = BonusExpSp(repoRoot);
        return table[Math.Min(validMemberCount, 9)];
    }
}