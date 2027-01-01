using Fineage.LoadTest.Travel;
using Fineage.QaBots.Oracle;
using Xunit;

namespace Fineage.QaBots.Tests;

public sealed class GatekeeperRoutesTests
{
    static readonly string Root = AcisClassSkillOracle.FindRepoRoot();

    [Fact]
    public void Acis_has_gludin_teleport_row_with_18000_adena()
    {
        var acis = new AcisTeleportXmlIndex(Root);
        var gludin = acis.Rows.First(r => r.Price == 18000 && r.X is > -81_000 and < -80_000);
        Assert.Equal(-3043, gludin.Z);
    }

    [Fact]
    public void Fineage_roxxy_gludin_matches_acis_after_datapack_import()
    {
        var acis = new AcisTeleportXmlIndex(Root);
        Assert.True(acis.TryMatchByCoordsAndAdenaPrice(
            -80826, 149775, -3043, 18000, GatekeeperRoutes.CoordTolerance, out var row));
        Assert.Equal(15, row.Id);

        string dataDir = GatekeeperDirectory.ResolveDataDir(null);
        var dir = GatekeeperDirectory.Load(dataDir);
        var mismatches = new GatekeeperRoutes(acis).CompareToAcis(dir)
            .Where(m => m.GatekeeperNpcId == 30006 && m.LocationId == 0)
            .ToList();
        Assert.Empty(mismatches);
    }

    [Fact]
    public void All_normal_adena_gatekeeper_destinations_match_acis_pin()
    {
        string dataDir = GatekeeperDirectory.ResolveDataDir(null);
        var dir = GatekeeperDirectory.Load(dataDir);
        new GatekeeperRoutes(Root).AssertFineageMatchesAcis(dir);
    }

    [Fact]
    public void Compare_flags_no_row_when_adena_fee_does_not_match_acis_price_at_coords()
    {
        var dest = new TeleportDestination(30006, "NORMAL", 0, "Gludin", -80826, 149775, -3043);
        var lookup = new StubTeleportLookup(new AcisTeleportRow(15, dest.X, dest.Y, dest.Z, 18001, false));
        var mismatches = GatekeeperRoutes.CompareDestination(dest, fineageAdenaFee: 18000, lookup);
        Assert.Single(mismatches);
        Assert.Equal("acis_match", mismatches[0].Field);
    }

    sealed class StubTeleportLookup(AcisTeleportRow row) : IAcisTeleportLookup
    {
        public bool TryMatchByCoords(int x, int y, int z, int coordTolerance, out AcisTeleportRow match)
        {
            if (Math.Abs(row.X - x) <= coordTolerance &&
                Math.Abs(row.Y - y) <= coordTolerance &&
                Math.Abs(row.Z - z) <= coordTolerance)
            {
                match = row;
                return true;
            }

            match = default;
            return false;
        }

        public bool TryMatchByCoordsAndAdenaPrice(
            int x, int y, int z, int adenaPrice, int coordTolerance, out AcisTeleportRow match) =>
            TryMatchByCoords(x, y, z, coordTolerance, out match) && match.Price == adenaPrice;
    }
}