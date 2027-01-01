using Fineage.Accounts;
using Fineage.Protocol;
using Fineage.Zone.Drops;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis / #1516 deep-blue drop anti-leech: stored max attacker level and per-group pre-roll (Refs #1516).</summary>
public sealed class DeepBlueDropTests
{
    const int Gremlin = 20001;
    const int Slow = 1160;
    const int Spoil = 254;
    const int X = NetTestKit.ElfX;
    const int Y = NetTestKit.ElfY;
    const int Z = NetTestKit.ElfZ;

    static DropCatalog GuaranteedGremlinDrops() => DropCatalog.From(new Dictionary<int, DropNpcDefinition>
    {
        [Gremlin] = new()
        {
            NpcId = Gremlin,
            Death = new DropDeathDefinition
            {
                Categories =
                [
                    new DropCategoryDefinition
                    {
                        CategoryId = 0,
                        Drops = [new DropItemDefinition { ItemId = 57, Min = 9, Max = 9, Chance = 1_000_000 }]
                    }
                ]
            },
            Spoil = new DropSpoilDefinition
            {
                Drops = [new DropItemDefinition { ItemId = 1864, Min = 1, Max = 1, Chance = 1_000_000 }]
            }
        }
    });

    /// <summary>Rnd.NextDouble always 0 → deep-blue allow gate and droplist chances always succeed when allowed.</summary>
    sealed class AlwaysLowDropRandom : Random
    {
        public override double NextDouble() => 0;
    }

    [Fact]
    public async Task High_level_damager_logs_off_before_low_finisher_gets_no_drop_or_spoil()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            dropCatalog: GuaranteedGremlinDrops(),
            dropRandom: new AlwaysLowDropRandom());
        var mob = kit.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        mob.Level = 5;

        var (highSession, high) = await kit.EnterAsync(classId: 25, level: 80, x: mob.X + 10, y: mob.Y, z: mob.Z);
        high.KnownSkills[Spoil] = 11;
        high.CurMp = 500;
        Assert.Null(await kit.World.TrySkillUseAsync(highSession, Spoil, mob.ObjectId, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(highSession);

        kit.World.ApplyNpcDamageOnStep(high, mob, 100);
        Assert.Equal(80, mob.HighestAttackerLevel);

        await kit.World.LeaveAsync(highSession, CancellationToken.None);

        var (_, low) = await kit.EnterAsync(classId: 25, level: 5, x: mob.X + 10, y: mob.Y, z: mob.Z);
        kit.World.ApplyNpcDamageOnStep(low, mob, mob.MaxHp);
        Assert.True(mob.Dead);
        Assert.Equal(0, kit.World.GroundItemCount());
        Assert.Empty(mob.SweepItems);
    }

    [Fact]
    public async Task High_level_debuff_then_low_finisher_gets_no_drop()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.LoadDefault(),
            "elven_starting",
            dropCatalog: GuaranteedGremlinDrops(),
            dropRandom: new AlwaysLowDropRandom());
        var mob = kit.World.SpawnMonsterAt(Gremlin, X + 90, Y, Z);
        mob.Level = 5;

        var (highSession, high) = await kit.EnterAsync(classId: 25, level: 80, x: mob.X + 10, y: mob.Y, z: mob.Z);
        high.KnownSkills[Slow] = 1;
        high.CurMp = 500;
        Assert.Null(await kit.World.TrySkillUseAsync(highSession, Slow, mob.ObjectId, CancellationToken.None));
        await kit.World.CompleteCastNowAsync(highSession);
        Assert.Equal(80, mob.HighestAttackerLevel);
        Assert.NotEmpty(mob.HateList);

        var (_, low) = await kit.EnterAsync(classId: 25, level: 5, x: mob.X + 12, y: mob.Y, z: mob.Z);
        kit.World.ApplyNpcDamageOnStep(low, mob, mob.MaxHp);
        Assert.True(mob.Dead);
        Assert.Equal(0, kit.World.GroundItemCount());
    }

    [Fact]
    public async Task Mob_full_reset_clears_stored_highest_attacker_so_next_kill_drops_normally()
    {
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            Map(),
            "deep-blue-reset",
            combatRandom: new Random(9824),
            dropCatalog: GuaranteedGremlinDrops(),
            dropRandom: new AlwaysLowDropRandom());
        Assert.True(kit.World.TryGetEntityById(9_620_002, out var mob));
        mob.Level = 5;
        const int HomeX = X;
        const int HomeY = Y;

        var (_, player) = await kit.EnterAsync(classId: 25, level: 5, x: HomeX + 55, y: HomeY, z: Z);
        kit.World.ApplyNpcDamageOnStep(player, mob, 100);
        player.Level = 80;
        kit.World.ApplyNpcDamageOnStep(player, mob, 1);
        Assert.Equal(80, mob.HighestAttackerLevel);

        mob.X = HomeX + 400;
        mob.Y = HomeY;
        kit.World.TeleportPlayer(player.Session!, HomeX + 6_000, HomeY, Z);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        Assert.Equal(0, mob.HighestAttackerLevel);
        Assert.Empty(mob.DamageBy);

        player.Level = 5;
        player.X = mob.X + 10;
        kit.World.ApplyNpcDamageOnStep(player, mob, mob.MaxHp);
        Assert.True(mob.Dead);
        Assert.True(kit.World.GroundItemCount() >= 1);
    }

    [Fact]
    public async Task Pet_kill_uses_max_of_pet_and_owner_level_for_deep_blue()
    {
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            dropCatalog: GuaranteedGremlinDrops(),
            dropRandom: new AlwaysLowDropRandom());
        var owner = await bench.EnterAsync("deepleech", "Deep", [new StoredItem(57, 1000, -1), new StoredItem(2375, 1, -1)],
            level: 80, x: X, y: Y, z: Z);
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory!.Items.Single(i => i.ItemId == 2375).ObjectId,
            CancellationToken.None));
        bench.World.ResolvePendingHitNow(owner.Player);
        var wolf = bench.World.SummonOfOnStep(owner.Player);
        Assert.NotNull(wolf);

        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 50, Y, Z);
        mob.Level = 5;
        bench.World.ApplyNpcDamageOnStep(wolf!, mob, mob.MaxHp);
        Assert.Equal(80, mob.HighestAttackerLevel);
        Assert.True(mob.Dead);
        Assert.Equal(0, bench.World.GroundItemCount());
    }

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["deep-blue-reset"] = new("deep-blue-reset", true,
            [
                new SpawnNpcDefinition(9_620_002, Gremlin, "Gremlin", X + 55, Y, Z, 0,
                    true, 230, 140f, 60f, 10, 0, "", "Monster",
                    Level: 14, Exp: 424, Sp: 16, PAtk: 27.246, PDef: 71.082, MAtk: 18.606, MDef: 47.327,
                    AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true)
            ])
        });
}