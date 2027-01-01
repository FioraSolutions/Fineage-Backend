using System.Globalization;
using System.Xml.Linq;

namespace Fineage.QaBots.Oracle;

public readonly record struct AcisTeleportRow(int Id, int X, int Y, int Z, int Price, bool Noble);

public interface IAcisTeleportLookup
{
    bool TryMatchByCoords(int x, int y, int z, int coordTolerance, out AcisTeleportRow match);

    /// <summary>aCis reuses the same XYZ for multiple teleport ids with different gatekeeper prices.</summary>
    bool TryMatchByCoordsAndAdenaPrice(int x, int y, int z, int adenaPrice, int coordTolerance, out AcisTeleportRow match);
}

/// <summary>aCis <c>data/xml/teleportLocations.xml</c> (382 datapack).</summary>
public sealed class AcisTeleportXmlIndex : IAcisTeleportLookup
{
    readonly List<AcisTeleportRow> _rows = [];

    public AcisTeleportXmlIndex(string repoRoot)
    {
        string path = Path.Combine(repoRoot, "ref", "acis-382-stable", "data", "xml", "teleportLocations.xml");
        if (!File.Exists(path))
            throw new FileNotFoundException($"aCis teleportLocations.xml missing: {path}");
        var doc = XDocument.Load(path);
        foreach (var node in doc.Root?.Elements().Where(e => e.Name.LocalName == "teleport") ?? [])
        {
            int id = int.Parse(node.Attribute("id")!.Value, CultureInfo.InvariantCulture);
            int x = ReadCoord(node, "x", "loc_x");
            int y = ReadCoord(node, "y", "loc_y");
            int z = ReadCoord(node, "z", "loc_z");
            int price = int.Parse(node.Attribute("price")!.Value, CultureInfo.InvariantCulture);
            bool noble = node.Attribute("isNoble") is { } n && string.Equals(n.Value, "true", StringComparison.OrdinalIgnoreCase)
                || node.Attribute("fornoble") is { } f && f.Value == "1";
            _rows.Add(new AcisTeleportRow(id, x, y, z, price, noble));
        }
    }

    public IReadOnlyList<AcisTeleportRow> Rows => _rows;

    public bool TryMatchByCoords(int x, int y, int z, int coordTolerance, out AcisTeleportRow match)
    {
        foreach (var row in _rows)
        {
            if (WithinTolerance(row, x, y, z, coordTolerance))
            {
                match = row;
                return true;
            }
        }

        match = default;
        return false;
    }

    public bool TryMatchByCoordsAndAdenaPrice(
        int x, int y, int z, int adenaPrice, int coordTolerance, out AcisTeleportRow match)
    {
        foreach (var row in _rows)
        {
            if (row.Price == adenaPrice && WithinTolerance(row, x, y, z, coordTolerance))
            {
                match = row;
                return true;
            }
        }

        match = default;
        return false;
    }

    static bool WithinTolerance(AcisTeleportRow row, int x, int y, int z, int tolerance) =>
        Math.Abs(row.X - x) <= tolerance &&
        Math.Abs(row.Y - y) <= tolerance &&
        Math.Abs(row.Z - z) <= tolerance;

    static int ReadCoord(XElement node, string primary, string alternate)
    {
        if (node.Attribute(primary) is { } a)
            return int.Parse(a.Value, CultureInfo.InvariantCulture);
        if (node.Attribute(alternate) is { } b)
            return int.Parse(b.Value, CultureInfo.InvariantCulture);
        throw new InvalidDataException($"teleport id={node.Attribute("id")?.Value}: missing {primary}");
    }
}