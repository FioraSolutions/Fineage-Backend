using System.Globalization;

namespace Fineage.Game.L10n;

/// <summary>
/// Retail <c>/loc</c> system-message lines (Mobius <c>getMapRegionLocId</c> → <c>SystemMessageId</c>).
/// English templates are the single source of truth; <c>data/l10n/&lt;locale&gt;/strings.json</c> uses the same
/// <c>{0},{1},{2}</c> patterns under <see cref="L10nKey"/>.
/// </summary>
public static class LocSystemMessageCatalog
{
    /// <param name="EnglishFormat">
    /// .NET format with <c>{0}</c>/<c>{1}</c>/<c>{2}</c> where retail used <c>$s1</c>/<c>$s2</c>/<c>$s3</c>.
    /// When <see cref="IncludesCoordinates"/> is false, the format has no placeholders (message 3065).
    /// </param>
    public readonly record struct Entry(int MessageId, string EnglishFormat, bool IncludesCoordinates)
    {
        public string L10nKey => LocSystemMessageCatalog.L10nKey(MessageId);
    }

    public const string EnglishSourceAcis =
        "L2J_aCis_382 SystemMessageId.java (Interlude C6 client systemmsg-e.dat parity)";

    /// <summary>Mobius/map-regions ids not present in aCis C6; region cells often empty — see issue #1529.</summary>
    public const string EnglishSourceMobiusMapRegions =
        "Mobius/L2J extended LOC ids referenced from data/map-regions.json (not in aCis C6 export)";

    static readonly Dictionary<int, Entry> ById = Build();

    public static IReadOnlyCollection<int> MessageIds => ById.Keys;

    public static string L10nKey(int messageId) => $"user_command.loc.{messageId}";

    public static bool TryGet(int messageId, out Entry entry) => ById.TryGetValue(messageId, out entry);

    public static bool Contains(int messageId) => ById.ContainsKey(messageId);

    public static string FormatEnglish(in Entry entry, int x, int y, int z)
    {
        if (!entry.IncludesCoordinates)
            return entry.EnglishFormat;
        return string.Format(CultureInfo.InvariantCulture, entry.EnglishFormat, x, y, z);
    }

    public static string FormatFallbackCoordinates(int x, int y, int z) =>
        string.Format(CultureInfo.InvariantCulture, "Current location: {0}, {1}, {2}", x, y, z);

    public static string CoordString(int value) => value.ToString(CultureInfo.InvariantCulture);

    static Dictionary<int, Entry> Build()
    {
        // Source: aCis SystemMessageId.java (Interlude C6 / systemmsg-e.dat), $s* → {0}..{2}.
        Entry[] rows =
        [
            new(910, "Current location : {0}, {1}, {2} (Near Talking Island Village)", true),
            new(911, "Current location : {0}, {1}, {2} (Near Gludin Village)", true),
            new(912, "Current location : {0}, {1}, {2} (Near the Town of Gludio)", true),
            new(913, "Current location : {0}, {1}, {2} (Near the Neutral Zone)", true),
            new(914, "Current location : {0}, {1}, {2} (Near the Elven Village)", true),
            new(915, "Current location : {0}, {1}, {2} (Near the Dark Elf Village)", true),
            new(916, "Current location : {0}, {1}, {2} (Near the Town of Dion)", true),
            new(917, "Current location : {0}, {1}, {2} (Near the Floran Village)", true),
            new(918, "Current location : {0}, {1}, {2} (Near the Town of Giran)", true),
            new(919, "Current location : {0}, {1}, {2} (Near Giran Harbor)", true),
            new(920, "Current location : {0}, {1}, {2} (Near the Orc Village)", true),
            new(921, "Current location : {0}, {1}, {2} (Near the Dwarven Village)", true),
            new(922, "Current location : {0}, {1}, {2} (Near the Town of Oren)", true),
            new(923, "Current location : {0}, {1}, {2} (Near Hunters Village)", true),
            new(924, "Current location : {0}, {1}, {2} (Near Aden Castle Town)", true),
            new(925, "Current location : {0}, {1}, {2} (Near the Coliseum)", true),
            new(926, "Current location : {0}, {1}, {2} (Near Heine)", true),
            new(1222, "Current location : {0}, {1}, {2} (GM Consultation Service)", true),
            new(1537, "Current Location: {0}, {1}, {2} (near Rune Village)", true),
            new(1538, "Current Location: {0}, {1}, {2} (near the Town of Goddard)", true),
            new(1643, "Current Location: {0}, {1}, {2} (Dimensional Gap)", true),
            new(1659, "Current Location: {0}, {1}, {2} (Cemetery of the Empire)", true),
            new(1714, "Current Location: {0}, {1}, {2} (Near the Town of Schuttgart)", true),
            new(1924, "Current Location: {0}, {1}, {2} (Near the Primeval Isle)", true),
            // Not in aCis C6; kept for map-regions.json locId parity (spirit_cave maps:[] — unreachable).
            new(2189, "Current Location: {0}, {1}, {2} (near Kamael Village)", true),
            // southern_wasteland has grid cells; string from L2J Mobius LOC_WASTELANDS lineage.
            new(2190, "Current Location: {0}, {1}, {2} (Near south of Wastelands Camp)", true),
            // border_of_nightmare maps:[] — unreachable; retail line has no coordinates (Mobius 3065).
            new(3065, "Current location: Inside the Chamber of Delusion", false),
        ];

        var map = new Dictionary<int, Entry>(rows.Length);
        foreach (var row in rows)
        {
            if (!map.TryAdd(row.MessageId, row))
                throw new InvalidOperationException($"duplicate loc system message id {row.MessageId}");
        }

        return map;
    }
}