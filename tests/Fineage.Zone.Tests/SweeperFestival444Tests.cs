using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>FIN-1037 PR B: aCis <c>TARGET_AREA_CORPSE_MOB</c> Festive Sweeper (444).</summary>
[Trait("Category", "Integration")]
public sealed class SweeperFestival444Tests
{
    const int FestiveSweeper = 444;
    const int Sweeper = 42;
    const int Gremlin = 20001;
    const int Stem = 1864;
    const int PrimaryObj = 9_444_001;
    const int InRange1 = 9_444_002;
    const int InRange2 = 9_444_003;
    const int OutOfRange = 9_444_004;
    const int Unspoiled = 9_444_005;
    const int Living = 9_444_006;
    const int StrangerSpoil = 9_444_007;
    static readonly CancellationToken Ct = CancellationToken.None;

    static NetTestKit Kit()
    {
        int cx = NetTestKit.ElfX + 200;
        int cy = NetTestKit.ElfY;
        int cz = NetTestKit.ElfZ;
        var npcs = new List<SpawnNpcDefinition>
        {
            new(PrimaryObj, Gremlin, "Primary", cx, cy, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
            new(InRange1, Gremlin, "In1", cx + 80, cy, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
            new(InRange2, Gremlin, "In2", cx, cy + 100, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
            new(OutOfRange, Gremlin, "Far", cx + 250, cy, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
            new(Unspoiled, Gremlin, "Clean", cx + 60, cy + 60, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
            new(Living, Gremlin, "Alive", cx + 40, cy - 40, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
            new(StrangerSpoil, Gremlin, "Other", cx - 70, cy, cz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, Aggressive: false, AggroRange: 0),
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["sweeper-444"] = new("sweeper-444", true, npcs) }),
            "sweeper-444",
            geo: GeoEngine.Empty);
    }

    static void Kill(NetTestKit kit, ZoneEntity mob, int spoilerId)
    {
        mob.SpoilerObjectId = spoilerId;
        mob.CurHp = 0;
        mob.Dead = true;
        kit.World.SetDecayAtMs(mob, kit.Now.ToUnixTimeMilliseconds() + 60_000);
        mob.SweepItems.Clear();
        mob.SweepItems.Add(new Fineage.Zone.Drops.DropStack(Stem, 2));
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, ZoneEntity Primary)> EnterAsync()
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: 54, race: 4, level: 78);
        int spoilerId = player.ObjectId;
        player.KnownSkills[FestiveSweeper] = 1;
        player.KnownSkills[Sweeper] = 1;
        player.CurMp = player.MaxMp = 5000;
        Assert.True(kit.World.TryGetEntityById(PrimaryObj, out var primary));
        Assert.True(kit.World.TryGetEntityById(InRange1, out var in1));
        Assert.True(kit.World.TryGetEntityById(InRange2, out var in2));
        Assert.True(kit.World.TryGetEntityById(OutOfRange, out var far));
        Assert.True(kit.World.TryGetEntityById(Unspoiled, out var clean));
        Assert.True(kit.World.TryGetEntityById(Living, out var alive));
        Assert.True(kit.World.TryGetEntityById(StrangerSpoil, out var other));

        foreach (var m in new[] { primary!, in1!, in2!, far!, clean!, alive!, other! })
            m.MaxHp = m.CurHp = 5000;

        Kill(kit, primary!, spoilerId);
        Kill(kit, in1!, spoilerId);
        Kill(kit, in2!, spoilerId);
        Kill(kit, far!, spoilerId);
        Kill(kit, other!, spoilerId + 99_999); // stranger spoiler
        Kill(kit, clean!, 0);
        // Living mob stays up

        player.X = primary!.X + 30;
        player.Y = primary.Y;
        return (kit, session, player, primary);
    }

    [Fact]
    public async Task Festive_sweeper_loots_spoiled_corpses_in_affect_range_and_consumes_them()
    {
        var (kit, session, player, primary) = await EnterAsync();
        int mpBefore = player.CurMp;
        long stemBefore = player.Inventory!.CountOf(Stem);

        var sweepIds = kit.World.CorpseAffectTargetIds(player, primary, FestiveSweeper);
        Assert.Equal([PrimaryObj, InRange1, InRange2], sweepIds);

        Assert.Null(await kit.World.TrySkillUseAsync(session, FestiveSweeper, primary.ObjectId, Ct));
        await kit.World.CompleteCastNowAsync(session);

        Assert.Equal(6, player.Inventory.CountOf(Stem));
        Assert.Equal(mpBefore - 12, player.CurMp);
        Assert.False(kit.World.TryGetEntityById(PrimaryObj, out _));
        Assert.False(kit.World.TryGetEntityById(InRange1, out _));
        Assert.False(kit.World.TryGetEntityById(InRange2, out _));
        Assert.True(kit.World.TryGetEntityById(OutOfRange, out var far));
        Assert.Equal(2, far!.SweepItems.Sum(s => s.Count));
        Assert.True(kit.World.TryGetEntityById(Unspoiled, out _));
        Assert.True(kit.World.TryGetEntityById(Living, out var alive));
        Assert.True(alive!.CurHp > 0);
        Assert.True(kit.World.TryGetEntityById(StrangerSpoil, out var stolen));
        Assert.Equal(2, stolen!.SweepItems.Sum(s => s.Count));
    }

    [Fact]
    public async Task Single_sweeper_42_still_sweeps_one_corpse()
    {
        var (kit, session, player, primary) = await EnterAsync();
        long stemBefore = player.Inventory!.CountOf(Stem);
        Assert.Null(await kit.World.TrySkillUseAsync(session, Sweeper, primary.ObjectId, Ct));
        await kit.World.CompleteCastNowAsync(session);
        Assert.Equal(stemBefore + 2, player.Inventory.CountOf(Stem));
        Assert.False(kit.World.TryGetEntityById(PrimaryObj, out _));
        Assert.True(kit.World.TryGetEntityById(InRange1, out var left));
        Assert.Equal(2, left!.SweepItems.Sum(s => s.Count));
    }
}