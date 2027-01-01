using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis player bow MP per shot (<c>Creature.doAttack</c> / <c>weaponItem.getMpConsume()</c>);
/// expectations from <see cref="AcisBowMpOracle"/> (aCis item XML), not Fineage item templates.
/// </summary>
[Trait("Category", "Integration")]
public sealed class AcisBowMpConsumptionTests
{
    const int MobId = 9_400_001;
    const int ShortBow = 13;
    const int WoodenArrow = 17;

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["bow-mp"] = new("bow-mp", true,
            [
                new SpawnNpcDefinition(MobId, 90000 + 1, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> SetupBowAsync(
        int bowId, int arrowId, int arrows, int curMp)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(), "bow-mp");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0);
        player.CurMp = curMp;
        player.MaxMp = Math.Max(player.MaxMp, curMp + 100);
        var bag = player.Inventory!;
        bag.Equip(bag.Add(bowId));
        if (arrows > 0)
            bag.Add(arrowId, arrows);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        return (kit, session, player, rec);
    }

    static int ArrowCount(ZoneEntity player, int arrowId) =>
        player.Inventory!.Items.Where(i => i.ItemId == arrowId).Sum(i => i.Count);

    static bool SawNotEnoughMp(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Any(m => ((SystemMessageMsg)m[1]!).Id == ZoneWorld.SysMsgNotEnoughMp);

    [Fact]
    public async Task Each_bow_shot_pays_acis_weapon_mp_consume_once()
    {
        int cost = AcisBowMpOracle.MpConsume(ShortBow);
        var (kit, session, player, _) = await SetupBowAsync(ShortBow, WoodenArrow, arrows: 5, curMp: cost * 3 + 10);
        int mp0 = player.CurMp;
        int arrows0 = ArrowCount(player, WoodenArrow);

        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        Assert.Equal(mp0 - cost, player.CurMp);
        Assert.Equal(arrows0 - 1, ArrowCount(player, WoodenArrow));
    }

    [Fact]
    public async Task Insufficient_mp_refuses_the_shot_without_spending_mp_or_arrows()
    {
        int cost = AcisBowMpOracle.MpConsume(ShortBow);
        var (kit, session, player, rec) = await SetupBowAsync(ShortBow, WoodenArrow, arrows: 5, curMp: cost - 1);
        int mp0 = player.CurMp;
        int arrows0 = ArrowCount(player, WoodenArrow);

        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));

        Assert.True(SawNotEnoughMp(rec));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Equal(mp0, player.CurMp);
        Assert.Equal(arrows0, ArrowCount(player, WoodenArrow));
    }

    [Fact]
    public async Task Two_shots_consume_mp_and_arrows_exactly_once_each()
    {
        int cost = AcisBowMpOracle.MpConsume(ShortBow);
        var (kit, session, player, _) = await SetupBowAsync(ShortBow, WoodenArrow, arrows: 5, curMp: cost * 2 + 5);
        int mp0 = player.CurMp;
        int arrows0 = ArrowCount(player, WoodenArrow);

        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));
        player.Intent.NextAutoAttackUnixMs = 0;
        player.Attack.ResetAttackCycle();
        Assert.Null(await kit.World.TryAttackAsync(session, MobId, CancellationToken.None));

        Assert.Equal(mp0 - cost * 2, player.CurMp);
        Assert.Equal(arrows0 - 2, ArrowCount(player, WoodenArrow));
    }
}