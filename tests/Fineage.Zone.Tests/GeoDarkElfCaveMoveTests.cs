using Fineage.Zone.Geo;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// #1375: Dark Elf Village cave (tile <c>20_18</c>) multilayer corridor — client floor clicks below the walked
/// geo layer must not rewind the whole segment to the origin (Mobius CT0 <c>GeoEngine.checkMove</c>).
/// </summary>
public sealed class GeoDarkElfCaveMoveTests
{
    static GeoEngine? Load2018()
    {
        string? dir = GeoEngineTests.FindGeoDir();
        if (dir == null || !File.Exists(Path.Combine(dir, "20_18.l2j")))
            return null;
        var geo = GeoEngine.LoadDirectory(dir);
        return geo.HasGeo(15_121, 15_992) ? geo : null;
    }

    [Theory]
    [MemberData(nameof(CarpetCorridorMoves))]
    public void Hand_statue_corridor_reaches_destination_xy_with_path_z((int Ox, int Oy, int Oz, int Tx, int Ty, int Tz) line)
    {
        var geo = Load2018();
        if (geo == null)
            return;

        var (x, y, z) = geo.MoveCheck(line.Ox, line.Oy, line.Oz, line.Tx, line.Ty, line.Tz, out bool blocked);
        Assert.False(blocked);
        Assert.Equal((line.Tx, line.Ty), (x, y));
        Assert.NotEqual((line.Ox, line.Oy), (x, y));
        Assert.InRange(z, line.Oz - 128, line.Oz + 16);
    }

    public static TheoryData<(int, int, int, int, int, int)> CarpetCorridorMoves { get; } = new()
    {
        (14952, 16041, -4376, 15501, 15938, -4411),
        (14993, 15994, -4368, 15436, 15870, -4408),
        (15431, 15863, -4368, 15334, 15883, -4405),
        (15121, 15992, -4368, 15334, 15883, -4405),
    };
}