using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>Player.doDie</c> / <c>onDieDropItem</c> PK karma drops (FIN-1038 PR C).
/// Expected gates and defaults are taken from pinned <c>ref/acis-382-stable/java/Player-doDie-drop/</c>, not Fineage code.
/// </summary>
public sealed class AcisPkDeathDropTests
{
    /// <summary>aCis <c>Config.KARMA_PK_LIMIT</c> ← <c>players.properties MinimumPKRequiredToDrop</c> default 5.</summary>
    const int AcisMinimumPkRequiredToDrop = 5;

    const int Stem = 1864;
    const int Sword = 1;
    const int X = 49_000, Y = 50_000, Z = -3000;

    static DeathDropRules ForcedKarmaDrops(int karmaPkLimit = AcisMinimumPkRequiredToDrop) =>
        DeathDropRules.Parse($$"""
            {
              "playerDropLimit": 0, "playerRateDrop": 0, "playerRateDropItem": 0,
              "playerRateDropEquip": 0, "playerRateDropEquipWeapon": 0,
              "karmaDropLimit": 10, "karmaRateDrop": 100, "karmaRateDropItem": 100,
              "karmaRateDropEquip": 100, "karmaRateDropEquipWeapon": 100,
              "karmaPkLimit": {{karmaPkLimit}},
              "nonDroppableItemIds": [57, 1147, 425, 1146, 461, 10, 2368, 7, 6, 2370, 2369]
            }
            """);

    static async Task<(NetTestKit Kit, ZoneEntity Killer, ZoneEntity Victim)> PairAsync(
        DeathDropRules drops, Random rnd, int victimLevel = 20)
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(),
            "elven_starting",
            deathDrop: drops,
            deathRandom: rnd);
        var (_, killer) = await kit.EnterAsync(classId: 0, race: 0, x: X, y: Y, z: Z);
        var (_, victim) = await kit.EnterAsync(classId: 0, race: 0, x: X + 30, y: Y, z: Z);
        victim.Level = victimLevel;
        victim.Exp = kit.Game.Classes!.Experience.ExpToBeLevel(victimLevel) + 1000;
        victim.Karma = 720;
        return (kit, killer, victim);
    }

    [Fact]
    public void Death_drop_data_matches_acis_minimum_pk_required_to_drop()
    {
        Assert.Equal(AcisMinimumPkRequiredToDrop, DeathDropRules.LoadDefault().KarmaPkLimit);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    [InlineData(6, true)]
    public async Task Karma_item_drop_requires_pk_at_least_acis_minimum(int pkKills, bool expectDrop)
    {
        var (kit, killer, pk) = await PairAsync(ForcedKarmaDrops(), new AlwaysLow());
        pk.PkKills = pkKills;
        Assert.Null(await kit.World.TryGiveItemAsync(pk.Session!, Stem, 1, default));

        kit.World.KillPlayerByNpcOnStep(pk, killer);

        if (expectDrop)
        {
            Assert.Equal(0, pk.Inventory!.CountOf(Stem));
            Assert.True(kit.World.GroundItemCount() >= 1);
        }
        else
        {
            Assert.Equal(1, pk.Inventory!.CountOf(Stem));
            Assert.Equal(0, kit.World.GroundItemCount());
        }
    }

    [Fact]
    public async Task Karma_drop_strips_equipped_weapons_at_karma_equip_weapon_rate()
    {
        var (kit, killer, pk) = await PairAsync(ForcedKarmaDrops(), new AlwaysLow());
        pk.PkKills = AcisMinimumPkRequiredToDrop;
        Assert.Null(await kit.World.TryGiveItemAsync(pk.Session!, Sword, 1, default));
        var sword = pk.Inventory!.Items.Single(i => i.ItemId == Sword);
        pk.Inventory.Equip(sword);
        Assert.True(sword.IsEquipped);

        kit.World.KillPlayerByNpcOnStep(pk, killer);

        Assert.DoesNotContain(pk.Inventory.Items, i => i.ItemId == Sword);
        Assert.True(kit.World.GroundItemCount() >= 1);
    }

    [Fact]
    public async Task Augmented_items_never_drop_on_pk_death_per_acis_isDropable()
    {
        var (kit, killer, pk) = await PairAsync(ForcedKarmaDrops(), new AlwaysLow());
        pk.PkKills = AcisMinimumPkRequiredToDrop;
        foreach (var row in pk.Inventory!.Items.ToList())
            pk.Inventory.Remove(row);
        Assert.Null(await kit.World.TryGiveItemAsync(pk.Session!, Sword, 1, default));
        var sword = pk.Inventory.Items.Single(i => i.ItemId == Sword);
        pk.Inventory.SetAugmentation(sword, 14561, 0);

        kit.World.KillPlayerByNpcOnStep(pk, killer);

        Assert.Equal(1, pk.Inventory.CountOf(Sword));
        Assert.Equal(0, kit.World.GroundItemCount());
    }

    [Fact]
    public async Task Immediate_relog_after_pk_death_does_not_restore_dropped_items()
    {
        var rules = ForcedKarmaDrops();
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            Fineage.Zone.Spawns.SpawnCatalog.LoadDefault(),
            "elven_starting",
            deathDrop: rules,
            deathRandom: new AlwaysLow());
        var character = kit.Create(classId: 0, race: 0, x: X, y: Y, z: Z, level: 20);
        var (session, pk) = await kit.EnterAsync(character);
        pk.PkKills = AcisMinimumPkRequiredToDrop;
        pk.Karma = 720;
        Assert.Null(await kit.World.TryGiveItemAsync(session, Stem, 2, default));
        var (_, killer) = await kit.EnterAsync(classId: 0, race: 0, x: X + 30, y: Y, z: Z);

        kit.World.KillPlayerByNpcOnStep(pk, killer);

        Assert.Equal(0, pk.Inventory!.CountOf(Stem));
        int groundStacks = kit.World.GroundItemCount();
        Assert.True(groundStacks >= 1);
        var stored = kit.Store.FindById(character.Account, character.CharacterId)!;
        Assert.Equal(0, stored.Items.Count(i => i.ItemId == Stem));

        Assert.True(kit.World.TryDetachPlayer(session, capturePersist: true, out _, out _));

        var relog = new ZoneSession();
        ZoneHandoffTestKit.BindSessionFromFreshSelect(
            relog,
            kit.Store,
            kit.World.SessionOwner,
            character.Account,
            character.CharacterId,
            kit.Now,
            kit.World,
            race: 0,
            sex: 0);
        Assert.True(await kit.World.TryEnterAsync(relog, CancellationToken.None));
        Assert.True(kit.World.TryGetLivePlayer(relog, out var live));
        Assert.Equal(0, live!.Inventory!.CountOf(Stem));
        Assert.Equal(0, kit.Store.FindById(character.Account, character.CharacterId)!.Items.Count(i => i.ItemId == Stem));
        Assert.Equal(groundStacks, kit.World.GroundItemCount());
    }

    /// <summary>Rnd.Next(100) always 0 → every percent check succeeds.</summary>
    sealed class AlwaysLow : Random
    {
        public override int Next(int maxValue) => 0;
    }
}