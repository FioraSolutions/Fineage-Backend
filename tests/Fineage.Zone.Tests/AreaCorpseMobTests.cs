using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1616 PR B: aCis <c>TARGET_AREA_CORPSE_MOB</c> (Corpse Burst 1155).</summary>
[Trait("Category", "Integration")]
public sealed class AreaCorpseMobTests
{
    const int CorpseBurst = 1155;
    const int Gremlin = 20001;
    const int CorpseObj = 9_416_001;
    const int Splash1 = 9_416_002;
    const int Splash2 = 9_416_003;
    static readonly CancellationToken Ct = CancellationToken.None;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    static NetTestKit Kit()
    {
        int cx = NetTestKit.ElfX + 80;
        int cy = NetTestKit.ElfY;
        int cz = NetTestKit.ElfZ;
        var npcs = new List<SpawnNpcDefinition>
        {
            new(CorpseObj, Gremlin, "CorpseAnchor", cx, cy, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
            new(Splash1, Gremlin, "Splash1", cx + 60, cy, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
            new(Splash2, Gremlin, "Splash2", cx, cy + 60, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["area-corpse"] = new("area-corpse", true, npcs) }),
            "area-corpse",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
    }

    static void Kill(NetTestKit kit, ZoneEntity mob)
    {
        mob.CurHp = 0;
        mob.Dead = true;
        kit.World.SetDecayAtMs(mob, kit.Now.ToUnixTimeMilliseconds() + 60_000);
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Corpse, ZoneEntity S1, ZoneEntity S2)> EnterAsync()
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 8, race: 0, level: 50);
        player.KnownSkills[CorpseBurst] = 1;
        player.CurMp = player.MaxMp = 5000;
        Assert.True(kit.World.TryGetEntityById(CorpseObj, out var corpse));
        Assert.True(kit.World.TryGetEntityById(Splash1, out var s1));
        Assert.True(kit.World.TryGetEntityById(Splash2, out var s2));
        foreach (var m in new[] { corpse!, s1!, s2! })
            m.MaxHp = m.CurHp = 80_000;
        Kill(kit, corpse!);
        return (kit, session, player, corpse!, s1!, s2!);
    }

    [Fact]
    public async Task Corpse_burst_on_living_primary_refused_without_approach()
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 8, level: 50);
        player.KnownSkills[CorpseBurst] = 1;
        Assert.True(kit.World.TryGetEntityById(Splash1, out var living));
        living!.MaxHp = living.CurHp = 5000;
        player.X = living.X + 80;

        var err = await kit.World.TrySkillUseAsync(session, CorpseBurst, living.ObjectId, Ct);
        Assert.Equal(SkillProtocol.Target, err);
        Assert.Equal(0, player.Intent.PendingCastSkillId);
    }

    [Fact]
    public async Task Corpse_burst_in_range_splashes_living_mobs_and_consumes_corpse()
    {
        var (kit, session, player, corpse, s1, s2) = await EnterAsync();
        player.X = corpse.X + 50;
        player.Y = corpse.Y;
        int hp1 = s1.CurHp;
        int hp2 = s2.CurHp;
        int mpBefore = player.CurMp;
        var splashIds = kit.World.HostileAffectTargetIds(player, corpse, CorpseBurst);
        Assert.Contains(s1.ObjectId, splashIds);
        Assert.Contains(s2.ObjectId, splashIds);

        Assert.Null(await kit.World.TrySkillUseAsync(session, CorpseBurst, corpse.ObjectId, Ct));
        await kit.World.CompleteCastNowAsync(session);

        Assert.False(kit.World.TryGetEntityById(CorpseObj, out _), "ConsumeBody despawns corpse primary");
        Assert.True(s1.CurHp < hp1);
        Assert.True(s2.CurHp < hp2);
        Assert.True(player.CurMp < mpBefore);
    }

    [Fact]
    public async Task Corpse_burst_out_of_range_queues_approach_then_splashes_and_consumes()
    {
        var (kit, session, player, corpse, s1, s2) = await EnterAsync();
        player.X = corpse.X + 500;
        int hp1 = s1.CurHp;
        int hp2 = s2.CurHp;
        int mpBefore = player.CurMp;

        Assert.Null(await kit.World.TrySkillUseAsync(session, CorpseBurst, corpse.ObjectId, Ct));
        Assert.Equal(CorpseBurst, player.Intent.PendingCastSkillId);
        Assert.Equal(corpse.ObjectId, player.Intent.ApproachTargetId);
        Assert.Equal(mpBefore, player.CurMp);

        for (int i = 0; i < 12; i++)
        {
            kit.Now = kit.Now.AddSeconds(1);
            await kit.World.RunPlayerCombatTickAsync(Ct);
            if (player.Intent.PendingCastSkillId == 0)
                break;
        }

        await kit.World.CompleteCastNowAsync(session);
        Assert.Equal(0, player.Intent.PendingCastSkillId);
        Assert.False(kit.World.TryGetEntityById(CorpseObj, out _));
        Assert.True(s1.CurHp < hp1);
        Assert.True(s2.CurHp < hp2);
        Assert.True(player.CurMp < mpBefore);
    }

    [Fact]
    public async Task Corpse_burst_mid_approach_decay_aborts_without_consume()
    {
        var (kit, session, player, corpse, _, _) = await EnterAsync();
        player.X = corpse.X + 500;
        int mpBefore = player.CurMp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, CorpseBurst, corpse.ObjectId, Ct));
        long eta = player.Intent.PendingCastAtUnixMs - kit.Now.ToUnixTimeMilliseconds();
        kit.World.SetDecayAtMs(corpse, kit.Now.ToUnixTimeMilliseconds() + Math.Max(500, eta / 2));
        kit.Now = kit.Now.AddMilliseconds(eta + 2000);
        kit.World.TickCorpseDecayNow();
        await kit.World.RunPlayerCombatTickAsync(Ct);
        Assert.Equal(mpBefore, player.CurMp);
        Assert.Equal(0, player.Intent.PendingCastSkillId);
    }
}