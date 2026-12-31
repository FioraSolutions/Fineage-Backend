using System.Text.Json;
using Fineage.Game.Services;

namespace Fineage.Game.Skills;

/// <summary>
/// aCis <c>ManaDamOverTime</c> rows from <c>data/skill-mdots.json</c>
/// (<c>EffectManaDamOverTime.java</c>, tick cadence from <c>L2Effect.startEffectTask</c>).
/// </summary>
public sealed class SkillMdotCatalog
{
    public const string FileName = "skill-mdots.json";

    public readonly record struct Mdot(int PeriodSeconds, bool Infinite, int[] TickCounts, double[] MpPerTick)
    {
        public int TickCountAt(int level) =>
            Infinite || TickCounts.Length == 0
                ? 0
                : TickCounts[Math.Clamp(level, 1, TickCounts.Length) - 1];

        public double MpAt(int level) =>
            MpPerTick.Length == 0 ? 0 : MpPerTick[Math.Clamp(level, 1, MpPerTick.Length) - 1];

        public int PeriodMs => Math.Max(1, PeriodSeconds) * 1000;
    }

    readonly Dictionary<int, Mdot> _byId;

    SkillMdotCatalog(Dictionary<int, Mdot> byId) => _byId = byId;

    public static readonly SkillMdotCatalog Empty = new([]);

    public int Count => _byId.Count;

    public bool TryGet(int skillId, out Mdot mdot) => _byId.TryGetValue(skillId, out mdot);

    public static SkillMdotCatalog LoadDefault()
    {
        var path = TeleportCatalog.FindFile(FileName);
        return path == null ? Empty : Parse(File.ReadAllText(path), path);
    }

    public static SkillMdotCatalog Parse(string json, string source = FileName)
    {
        using var doc = JsonDocument.Parse(json);
        var byId = new Dictionary<int, Mdot>();
        if (!doc.RootElement.TryGetProperty("skills", out var skills))
            throw new InvalidDataException($"{source} has no skills.");
        foreach (var row in skills.EnumerateArray())
        {
            int id = row.GetProperty("skillId").GetInt32();
            int period = row.TryGetProperty("periodSeconds", out var ps) ? ps.GetInt32() : 1;
            bool infinite = row.TryGetProperty("infinite", out var inf) && inf.GetBoolean();
            int[] counts = [];
            if (!infinite)
            {
                if (!row.TryGetProperty("counts", out var countsEl))
                    throw new InvalidDataException($"{source} skill {id} missing counts (not infinite).");
                counts = countsEl.EnumerateArray().Select(v => v.GetInt32()).ToArray();
            }

            var mp = row.GetProperty("mpPerTick").EnumerateArray().Select(v => v.GetDouble()).ToArray();
            if (id <= 0 || mp.Length == 0 || (!infinite && counts.Length == 0))
                continue;
            byId[id] = new Mdot(Math.Max(1, period), infinite, counts, mp);
        }

        return new SkillMdotCatalog(byId);
    }

    /// <summary>aCis <c>reduceCurrentMp(manaDam)</c>: whole amounts are exact; fractional val loses sub-units.</summary>
    public static int MpLossFromTick(double mpPerTick) =>
        mpPerTick <= 0 ? 0 : (int)Math.Floor(mpPerTick);
}