namespace Fineage.Zone.Geo;

/// <summary>One walkable geo cell layer (<paramref name="GeoX"/>/<paramref name="GeoY"/> + <paramref name="LayerIndex"/>).</summary>
public readonly record struct GeoCellLayer(int GeoX, int GeoY, int LayerIndex, int WorldZ, byte Nswe)
{
    public static GeoCellLayer Open(int geoX, int geoY) => new(geoX, geoY, 0, 0, GeoEngine.All);
}