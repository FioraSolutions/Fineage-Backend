using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Warlord pole AoE damage skills and polearm cleave (Mobius CT0 Interlude): multi-target
/// <see cref="HostileAffectTargets"/> at skill hit time and <c>doAttackHitByPole</c> splash.
/// </summary>
public sealed class WarlordCombatTests
{
    const int Warlord = 3;
    const int Whirlwind = 36;
    const int WildSweep = 245;
    const int GreatSpear = 16;
    const int SquiresSword = 2369;
    const int MobFront = 9_403_001;
    const int MobSide = 9_403_002;
    const int MobBehind = 9_403_003;
    const int MobFar = 9_403_004;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    static NetTestKit Kit()
    {
        int px = NetTestKit.ElfX;
        int py = NetTestKit.ElfY;
        int pz = NetTestKit.ElfZ;
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobFront, 90000 + 3001, "Front",
                px + 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobSide, 90000 + 3002, "Side",
                px + 50, py + 40, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobBehind, 90000 + 3003, "Behind",
                px - 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobFar, 90000 + 3004, "Far",
                px + 400, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["warlord"] = new("warlord", true, npcs)
            }),
            "warlord",
            geo: Fineage.Zone.Geo.GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> EnterWarlordAsync(
        bool pole = true)
    {
        var kit = Kit();
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.CurMp = player.MaxMp = 5000;
        player.KnownSkills[Whirlwind] = 5;
        player.KnownSkills[WildSweep] = 5;
        var bag = player.Inventory!;
        if (pole)
            bag.Equip(bag.Add(GreatSpear));
        else
            bag.Equip(bag.Add(SquiresSword));
        kit.World.RefreshGearSkills(player);
        foreach (int id in new[] { MobFront, MobSide, MobBehind, MobFar })
        {
            Assert.True(kit.World.TryGetEntityById(id, out var mob));
            mob!.MaxHp = mob.CurHp = 80_000;
        }
        return (kit, session, player, rec);
    }

    static async Task CastAndResolveAsync(NetTestKit kit, ZoneSession session, ZoneEntity player, int skillId, int targetId = 0)
    {
        Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, targetId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(3);
        kit.World.ResolvePendingHitNow(player);
    }

    [Fact]
    public async Task Equipped_pole_grants_multi_attack_from_item_skill()
    {
        var (kit, _, player, _) = await EnterWarlordAsync();
        Assert.True(kit.World.PlayerStats(player).AtkCountMax >= 5);
    }

    [Fact]
    public async Task Whirlwind_aura_without_target_hits_nearby_mobs_not_far_ones()
    {
        var (kit, session, player, rec) = await EnterWarlordAsync();
        int hpFront = kit.World.TryGetEntityById(MobFront, out var front) ? front!.CurHp : 0;
        int hpSide = kit.World.TryGetEntityById(MobSide, out var side) ? side!.CurHp : 0;
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;
        int hpFar = kit.World.TryGetEntityById(MobFar, out var far) ? far!.CurHp : 0;

        await CastAndResolveAsync(kit, session, player, Whirlwind, targetId: 0);

        Assert.True(front!.CurHp < hpFront);
        Assert.True(side!.CurHp < hpSide);
        Assert.True(behind!.CurHp < hpBehind);
        Assert.Equal(hpFar, far!.CurHp);

        var launched = rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillLaunched))
            .Single(a => (int)a[2]! == Whirlwind);
        var hits = Assert.IsType<SkillHitRow[]>(launched[5]);
        Assert.True(hits.Length >= 3);
    }

    [Fact]
    public async Task Wild_sweep_front_area_hits_in_front_not_behind()
    {
        var (kit, session, player, _) = await EnterWarlordAsync();
        Assert.Null(await kit.World.TryMoveAsync(session, NetTestKit.ElfX, NetTestKit.ElfY, NetTestKit.ElfZ, CancellationToken.None));
        session.SelectedTargetId = MobFront;
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;
        int hpFront = kit.World.TryGetEntityById(MobFront, out var front) ? front!.CurHp : 0;

        await CastAndResolveAsync(kit, session, player, WildSweep, MobFront);

        Assert.True(front!.CurHp < hpFront);
        Assert.Equal(hpBehind, behind!.CurHp);
    }

    [Fact]
    public async Task Pole_swing_broadcasts_trail_hits_and_splashes_in_front_arc()
    {
        var (kit, session, player, rec) = await EnterWarlordAsync();
        rec.Calls.Clear();
        session.SelectedTargetId = MobFront;
        int hpSide = kit.World.TryGetEntityById(MobSide, out var side) ? side!.CurHp : 0;
        int hpBehind = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;

        Assert.Null(await kit.World.TryAttackAsync(session, MobFront, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);

        var playerSwings = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Where(a => ((AttackMsg)a[1]!).AttackerObjectId == player.ObjectId)
            .Select(a => (AttackMsg)a[1]!)
            .ToList();
        var swing = playerSwings.First(s => s.TrailHits is { Length: > 0 });
        Assert.NotEmpty(swing.TrailHits!);
        Assert.True(side!.CurHp < hpSide, "side mob in frontal arc should take splash damage");
        Assert.Equal(hpBehind, behind!.CurHp);
    }

    [Fact]
    public async Task Sword_basic_attack_does_not_broadcast_trail_hits()
    {
        var (kit, session, player, rec) = await EnterWarlordAsync(pole: false);
        rec.Calls.Clear();
        session.SelectedTargetId = MobFront;
        Assert.Null(await kit.World.TryAttackAsync(session, MobFront, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        var playerSwings = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Where(a => ((AttackMsg)a[1]!).AttackerObjectId == player.ObjectId)
            .Select(a => (AttackMsg)a[1]!)
            .ToList();
        Assert.NotEmpty(playerSwings);
        Assert.All(playerSwings, s => Assert.Null(s.TrailHits));
    }
}