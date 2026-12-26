using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Interest;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>BE-7 (#1426): player <c>VisibleTo</c> follows <c>Knownlist</c> + <c>SameInstance</c>, not AOI enter radius.</summary>
[Trait("Category", "Integration")]
public sealed class CombatVisibleToKnownlistTests
{
    const int MobId = 9_426_001;
    const int SummonKat = 1111;
    const int AoiRange = 1_000;

    static SpawnCatalog SingleMobMap(int dx = 40) =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["be7"] = new("be7", true,
            [
                new SpawnNpcDefinition(MobId, 900_426, "Gremlin", NetTestKit.ElfX + dx, NetTestKit.ElfY, NetTestKit.ElfZ, 0,
                    true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });

    static (NetTestKit Kit, RangeAoi Aoi) Kit()
    {
        var aoi = new RangeAoi(AoiRange);
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled, SingleMobMap(), "be7", geo: GeoEngine.Empty, aoi: aoi);
        return (kit, aoi);
    }

    static void PlaceForgetSlackBand(RangeAoi aoi, NetTestKit kit, ZoneEntity player, ZoneEntity mob)
    {
        int dist = AoiRange + RangeAoi.ForgetSlack - 50;
        player.X = player.Session!.X = NetTestKit.ElfX;
        player.Y = player.Session.Y = NetTestKit.ElfY;
        player.Z = player.Session.Z = NetTestKit.ElfZ;
        mob.X = NetTestKit.ElfX + dist;
        mob.Y = NetTestKit.ElfY;
        mob.Z = NetTestKit.ElfZ;
        kit.World.MoveAoiNow(player.ObjectId, player.X, player.Y);
        kit.World.MoveAoiNow(mob.ObjectId, mob.X, mob.Y);
        Assert.False(aoi.CanSee(player.ObjectId, mob.ObjectId));
        Assert.True(aoi.StillKnown(player.ObjectId, mob.ObjectId));
        if (!player.Knownlist.Contains(mob.ObjectId))
            Assert.True(player.Knownlist.Add(mob.ObjectId));
    }

    [Fact]
    public async Task Target_select_and_auto_attack_keep_working_in_forget_slack_band()
    {
        var (kit, aoi) = Kit();
        var (session, player) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        PlaceForgetSlackBand(aoi, kit, player, mob);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Equal(MobId, session.SelectedTargetId);

        player.Intent.AutoAttackTargetId = MobId;
        mob.MaxHp = mob.CurHp = 100_000;
        player.MaxHp = player.CurHp = 100_000;
        player.Inventory!.Equip(player.Inventory.Add(1));

        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(MobId, player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Self_targeting_party_mate_and_own_servitor_pass_visible_to_gates()
    {
        var (kit, _) = Kit();
        var (session, player) = await kit.EnterAsync();
        player.KnownSkills[SummonKat] = 1;
        var (mateSession, mate) = await kit.EnterAsync();
        kit.World.FormQuestParty(player, mate);
        mate.X = mateSession.X = player.X + 30;
        mate.Y = mateSession.Y = player.Y;
        kit.World.MoveAoiNow(mate.ObjectId, mate.X, mate.Y);
        player.Knownlist.Add(mate.ObjectId);
        mate.Knownlist.Add(player.ObjectId);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, session.ObjectId, CancellationToken.None));
        Assert.Equal(session.ObjectId, session.SelectedTargetId);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, mate.ObjectId, CancellationToken.None));
        Assert.Equal(mate.ObjectId, session.SelectedTargetId);

        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        player.Knownlist.Add(kat.ObjectId);
        kat.X = player.X + 20;
        kat.Y = player.Y;
        kit.World.MoveAoiNow(kat.ObjectId, kat.X, kat.Y);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, kat.ObjectId, CancellationToken.None));
        Assert.Equal(kat.ObjectId, session.SelectedTargetId);
    }

    [Fact]
    public async Task Cross_instance_target_is_rejected_even_when_known()
    {
        var (kit, _) = Kit();
        var (session, player) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        player.Knownlist.Add(mob.ObjectId);
        mob.InstanceId = player.InstanceId + 1;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        Assert.Equal(0, session.SelectedTargetId);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Mob)> ArmedAttackerAsync()
    {
        var (kit, _) = Kit();
        var (session, player) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        if (!player.Knownlist.Contains(MobId))
            player.Knownlist.Add(MobId);
        player.Intent.AutoAttackTargetId = MobId;
        session.SelectedTargetId = MobId;
        return (kit, session, player, mob);
    }

    [Fact]
    public async Task Auto_attack_stops_when_target_despawns()
    {
        var (kit, _, player, mob) = await ArmedAttackerAsync();
        kit.World.DespawnNpcNow(mob.ObjectId);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Auto_attack_stops_when_target_dies()
    {
        var (kit, _, player, mob) = await ArmedAttackerAsync();
        mob.CurHp = 0;
        mob.Dead = true;
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Auto_attack_stops_when_target_leaves_knownlist()
    {
        var (kit, _, player, _) = await ArmedAttackerAsync();
        player.Knownlist.Remove(MobId);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
    }
}