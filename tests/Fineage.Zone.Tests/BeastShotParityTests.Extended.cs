using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class BeastShotParityTestsExtended
{
    const int SummonFelineKing = 1406;
    const int SpinSlashAura = 5136;
    const int SlashPhysical = 5135;
    const int SummonKat = 1111;
    const int BeastSoul = 6645;
    const int BeastSpirit = 6646;
    const int BeastBlessedSpirit = 6647;
    const int Gremlin = 20001;
    const int X = 46045, Y = 41251, Z = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static List<SystemMessageMsg> Lines(WorldBench bench) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Select(a => (SystemMessageMsg)a[1]!).ToList();

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Owner)> BenchAsync(Random? combatRandom = null)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: GeoEngine.Empty,
            combatRandom: combatRandom ?? new AlwaysLandCombatRandom());
        var owner = await bench.EnterAsync("beastx", "BeastX", [new StoredItem(57, 1000, -1)], level: 45, x: X, y: Y, z: Z);
        return (bench, clock, owner);
    }

    sealed class AlwaysLandCombatRandom : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    static async Task RunUntilSummonIdleAsync(WorldBench bench, MutableClock clock, ZoneEntity summon, int max = 400)
    {
        long Now() => clock.Now.ToUnixTimeMilliseconds();
        for (int i = 0; i < max; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(200);
            await bench.World.RunCombatTickAsync(Ct);
            if (summon.Summon!.PendingSkillId == 0 && summon.CastingUntilMs <= Now() && summon.PendingHit == null)
            {
                for (int flush = 0; flush < 40; flush++)
                {
                    clock.Now = clock.Now.AddMilliseconds(200);
                    await bench.World.RunCombatTickAsync(Ct);
                }
                return;
            }
        }
        Assert.Fail("summon did not finish");
    }

    static void OrderAttack(BenchPlayer owner, ZoneEntity summon, ZoneEntity mob)
    {
        owner.Session.SelectedTargetId = mob.ObjectId;
        summon.Summon!.TargetId = mob.ObjectId;
        summon.Summon.Following = false;
        summon.Summon.StartFollow = false;
    }

    sealed class NeverLandCombatRandom : Random
    {
        public override int Next(int maxValue) => maxValue > 0 ? maxValue - 1 : 0;
        public override int Next(int minValue, int maxValue) => maxValue > minValue ? maxValue - 1 : minValue;
    }

    [Fact]
    public async Task BeastShot_physical_skill_auto_one_soulstack_per_cast()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonFelineKing] = 1;
        owner.Player.Level = 78;
        var king = bench.World.SpawnServitor(owner.Player, SummonFelineKing, 1)!;
        king.CurMp = king.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
        owner.Player.Inventory!.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        int stack = owner.Player.Inventory.FindByItemId(BeastSoul)!.Count;
        owner.Session.SelectedTargetId = mob.ObjectId;
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.UseSkill, SkillId = SlashPhysical, TargetObjectId = mob.ObjectId }, Ct));
        await RunUntilSummonIdleAsync(bench, clock, king);
        Assert.True(owner.Player.Inventory.FindByItemId(BeastSoul)!.Count <= stack - 2);
        Assert.Contains(BeastSoul, owner.Player.AutoShots);
    }

    [Fact]
    public async Task BeastShot_dodged_physical_skill_spends_soulshot()
    {
        var (bench, clock, owner) = await BenchAsync(new NeverLandCombatRandom());
        owner.Player.KnownSkills[SummonFelineKing] = 1;
        var king = bench.World.SpawnServitor(owner.Player, SummonFelineKing, 1)!;
        king.CurMp = king.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
        owner.Player.Inventory!.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(BeastSoul)!.ObjectId, Ct));
        int stack = owner.Player.Inventory.FindByItemId(BeastSoul)!.Count;
        owner.Session.SelectedTargetId = mob.ObjectId;
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.UseSkill, SkillId = SlashPhysical, TargetObjectId = mob.ObjectId }, Ct));
        await RunUntilSummonIdleAsync(bench, clock, king);
        Assert.False(king.SoulshotCharged);
    }

    [Fact]
    public async Task BeastShot_blessed_over_plain_upgrades_plain_over_blessed_refused()
    {
        var (bench, _, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        owner.Player.Inventory!.Add(BeastBlessedSpirit, 5);
        owner.Player.Inventory.Add(BeastSpirit, 5);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(BeastBlessedSpirit)!.ObjectId, Ct));
        Assert.Equal(ZoneWorld.BlessedSpiritCharge, kat.SpiritshotCharge);
        int bss = owner.Player.Inventory.FindByItemId(BeastBlessedSpirit)!.Count;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(BeastSpirit)!.ObjectId, Ct));
        Assert.Equal(bss, owner.Player.Inventory.FindByItemId(BeastBlessedSpirit)!.Count);
        Assert.Equal(5, owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count);
        kat.SpiritshotCharge = ZoneWorld.SpiritCharge;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(BeastBlessedSpirit)!.ObjectId, Ct));
        Assert.Equal(ZoneWorld.BlessedSpiritCharge, kat.SpiritshotCharge);
    }

    [Fact]
    public async Task BeastShot_owner_death_leaves_beast_auto_on()
    {
        var (bench, clock, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonKat] = 1;
        _ = bench.World.SpawnServitor(owner.Player, SummonKat, 1);
        owner.Player.Inventory!.Add(BeastSoul, 5);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 50, Y, Z);
        bench.World.KillPlayerByNpcOnStep(owner.Player, mob);
        Assert.Contains(BeastSoul, owner.Player.AutoShots);
        await bench.World.RunCombatTickAsync(Ct);
    }

    [Fact]
    public void BeastShot_soulshot_inflates_npc_melee_roll_vs_plain()
    {
        var rnd = new AlwaysLandCombatRandom();
        const double pAtk = 400, pDef = 100;
        var plain = ZoneCombat.RollMelee(rnd, pAtk, pDef, 100, 0, 100, 30, soulshot: false, shotGrade: 0, shieldRate: 0, shieldDef: 0, attackerBow: false);
        var charged = ZoneCombat.RollMelee(rnd, pAtk, pDef, 100, 0, 100, 30, soulshot: true, shotGrade: 0, shieldRate: 0, shieldDef: 0, attackerBow: false);
        Assert.True(ZoneCombat.HitLanded(charged.Flags));
        Assert.True(charged.Damage > plain.Damage);
    }

    [Fact]
    public void BeastShot_summon_cast_time_shortens_with_spirit_at_cast_start()
    {
        var template = GameData.LoadDefault().Skills.Require(4707);
        var slow = ZoneCombat.AcisPlayerSkillCastTimes(4000, 500, magic: true, 500, 333,
            spiritshotChargedAtCastStart: false, staticHitTime: false, effectWhileCasting: false);
        var fast = ZoneCombat.AcisPlayerSkillCastTimes(4000, 500, magic: true, 500, 333,
            spiritshotChargedAtCastStart: true, staticHitTime: false, effectWhileCasting: false);
        Assert.True(fast.HitMs < slow.HitMs);
        Assert.Equal((int)(slow.HitMs * 0.70), fast.HitMs);
    }
}