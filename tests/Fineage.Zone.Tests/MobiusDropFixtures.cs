using Fineage.Accounts;
using Fineage.Zone.Drops;
using Fineage.Zone.Interest;
using Fineage.Game.Economy;
using Fineage.Zone.World;

namespace Fineage.Zone.Tests;

static class MobiusDropFixtures
{
    public static ZoneWorld WorldForDropTests(IAoi? aoi = null, IAccountStore? accounts = null) =>
        aoi == null
            ? TestZoneWorld.Own(new ZoneWorld(
                LoadTestCombatSettings.Disabled,
                expertisePenalty: true,
                trainerSpLearn: true,
                spawnRandom: new Random(MobiusDropTestSeed.DefaultSeed),
                dropRandom: new Random(MobiusDropTestSeed.DefaultSeed),
                accounts: accounts, adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate))
            : TestZoneWorld.Own(new ZoneWorld(
                LoadTestCombatSettings.Disabled,
                expertisePenalty: true,
                trainerSpLearn: true,
                aoi: aoi,
                spawnRandom: new Random(MobiusDropTestSeed.DefaultSeed),
                dropRandom: new Random(MobiusDropTestSeed.DefaultSeed),
                accounts: accounts,
                ledgerJournal: new MemoryLedgerJournal(), adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
}
