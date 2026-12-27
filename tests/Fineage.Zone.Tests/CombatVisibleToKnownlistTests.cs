using Fineage.Game;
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
    const int PowerStrike = 3;
    const int SquiresSword = 2369;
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

    static async Task ReconcileViaMoveAsync(NetTestKit kit, ZoneSession session, ZoneEntity entity)
    {
        Assert.Null(await kit.World.TryMoveAsync(session, entity.X + 1, entity.Y, entity.Z, CancellationToken.None));
    }

    static async Task PlacePlayerInForgetSlackBandAsync(
        NetTestKit kit, RangeAoi aoi, ZoneSession session, ZoneEntity player, ZoneEntity mob)
    {
        Assert.Contains(mob.ObjectId, player.Knownlist);
        int dist = AoiRange + RangeAoi.ForgetSlack - 50;
        int destX = mob.X - dist;
        Assert.Null(await kit.World.TryMoveAsync(session, destX, player.Y, player.Z, CancellationToken.None));
        Assert.False(aoi.CanSee(player.ObjectId, mob.ObjectId));
        Assert.True(aoi.StillKnown(player.ObjectId, mob.ObjectId));
        Assert.Contains(mob.ObjectId, player.Knownlist);
    }

    [Fact]
    public async Task Target_select_and_auto_attack_keep_working_in_forget_slack_band()
    {
        var (kit, aoi) = Kit();
        var (session, player) = await kit.EnterAsync();
        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        await PlacePlayerInForgetSlackBandAsync(kit, aoi, session, player, mob);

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
        Assert.Null(await kit.World.TryMoveAsync(mateSession, player.X + 30, player.Y, player.Z, CancellationToken.None));
        Assert.Contains(mate.ObjectId, player.Knownlist);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, session.ObjectId, CancellationToken.None));
        Assert.Equal(session.ObjectId, session.SelectedTargetId);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, mate.ObjectId, CancellationToken.None));
        Assert.Equal(mate.ObjectId, session.SelectedTargetId);

        var kat = kit.World.SpawnServitor(player, SummonKat, 1)!;
        await ReconcileViaMoveAsync(kit, session, player);
        Assert.Contains(kat.ObjectId, player.Knownlist);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, kat.ObjectId, CancellationToken.None));
        Assert.Equal(kat.ObjectId, session.SelectedTargetId);
    }

    [Fact]
    public async Task Self_attack_and_hostile_skill_stay_refused_even_when_visible_to_self_is_true()
    {
        var (kit, _) = Kit();
        var (session, player) = await kit.EnterAsync();
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[PowerStrike] = 1;
        int hp = player.CurHp;
        // First TryAttackAsync on an unselected id hits Mobius select-only in RequestAttack: it self-targets
        // and returns null instead of the "attack" refusal we assert below.
        Assert.Null(await kit.World.TrySelectTargetAsync(session, session.ObjectId, CancellationToken.None));

        Assert.Equal("attack", await kit.World.TryAttackAsync(session, session.ObjectId, CancellationToken.None));
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Equal(hp, player.CurHp);

        Assert.Equal(SkillProtocol.Target,
            await kit.World.TrySkillUseAsync(session, PowerStrike, session.ObjectId, CancellationToken.None));
        Assert.Equal(hp, player.CurHp);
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
        Assert.Contains(MobId, player.Knownlist);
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