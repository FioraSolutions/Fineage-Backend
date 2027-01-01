using System.Text.Json;
using Fineage.Game.Services;

namespace Fineage.Zone.Combat;

/// <summary>
/// aCis <c>HealOverTime</c> / <c>ManaHealOverTime</c> from <c>data/skill-hots.json</c>
/// (<c>EffectHealOverTime.onActionTime</c>, tick cadence from <c>L2Effect.startEffectTask</c>).
/// </summary>
public sealed class SkillHotCatalog
{
    public const string FileName = "skill-hots.json";

    public readonly record struct Hot(
        int PeriodSeconds,
        int[] TickCounts,
        double[]? HpPerTick,
        double[]? MpPerTick)
    {
        public int TickCountAt(int level) =>
            TickCounts.Length == 0
                ? 0
                : TickCounts[Math.Clamp(level, 1, TickCounts.Length) - 1];

        public double HpAt(int level) =>
            HpPerTick is not { Length: > 0 } hp
                ? 0
                : hp[Math.Clamp(level, 1, hp.Length) - 1];

        public double MpAt(int level) =>
            MpPerTick is not { Length: > 0 } mp
                ? 0
                : mp[Math.Clamp(level, 1, mp.Length) - 1];

        public int PeriodMs => Math.Max(1, PeriodSeconds) * 1000;
    }

    readonly Dictionary<int, Hot> _byId;

    SkillHotCatalog(Dictionary<int, Hot> byId) => _byId = byId;

    public static readonly SkillHotCatalog Empty = new([]);

    public int Count => _byId.Count;

    public bool TryGet(int skillId, out Hot hot) => _byId.TryGetValue(skillId, out hot);

    public static SkillHotCatalog LoadDefault()
    {
        var path = TeleportCatalog.FindFile(FileName)
            ?? throw new FileNotFoundException($"Required data file {FileName} was not found on disk.", FileName);
        return Parse(File.ReadAllText(path), path);
    }

    public static SkillHotCatalog Parse(string json, string source = FileName)
    {
        using var doc = JsonDocument.Parse(json);
        var byId = new Dictionary<int, Hot>();
        if (!doc.RootElement.TryGetProperty("skills", out var skills))
            throw new InvalidDataException($"{source} has no skills.");
        foreach (var row in skills.EnumerateArray())
        {
            int id = row.TryGetProperty("skillId", out var idEl) ? idEl.GetInt32() : 0;
            if (id <= 0)
                throw new InvalidDataException($"{source} row missing or invalid skillId.");
            if (!row.TryGetProperty("counts", out var countsEl))
                throw new InvalidDataException($"{source} skill {id} missing counts.");
            var counts = countsEl.EnumerateArray().Select(v => v.GetInt32()).ToArray();
            if (counts.Length == 0 || counts.Any(c => c <= 0))
                throw new InvalidDataException($"{source} skill {id} has invalid counts.");
            int period = row.TryGetProperty("periodSeconds", out var ps) ? ps.GetInt32() : 0;
            if (period <= 0)
                throw new InvalidDataException($"{source} skill {id} missing or invalid periodSeconds.");
            double[]? hp = row.TryGetProperty("hpPerTick", out var hpEl)
                ? hpEl.EnumerateArray().Select(v => v.GetDouble()).ToArray()
                : null;
            double[]? mp = row.TryGetProperty("mpPerTick", out var mpEl)
                ? mpEl.EnumerateArray().Select(v => v.GetDouble()).ToArray()
                : null;
            if (hp is null && mp is null)
                throw new InvalidDataException($"{source} skill {id} missing hpPerTick and mpPerTick.");
            if (hp is { Length: > 0 } && hp.Length != counts.Length)
                throw new InvalidDataException($"{source} skill {id} hpPerTick length must match counts.");
            if (mp is { Length: > 0 } && mp.Length != counts.Length)
                throw new InvalidDataException($"{source} skill {id} mpPerTick length must match counts.");
            if (byId.ContainsKey(id))
                throw new InvalidDataException($"{source} duplicate skillId {id}.");
            byId[id] = new Hot(period, counts, hp, mp);
        }

        return new SkillHotCatalog(byId);
    }

    /// <summary>aCis <c>EffectHealOverTime.calc()</c>: whole HP amounts; fractional val truncates toward zero on heal.</summary>
    public static int HpGainFromTick(double hpPerTick) =>
        hpPerTick <= 0 ? 0 : (int)Math.Floor(hpPerTick);

    /// <summary>aCis mana HOT uses the same lambda rounding as MP drains.</summary>
    public static int MpGainFromTick(double mpPerTick) =>
        mpPerTick <= 0 ? 0 : (int)Math.Floor(mpPerTick);
}