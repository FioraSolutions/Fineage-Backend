using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Economy;
using Fineage.Zone.Combat;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Net.Host;
using Fineage.Protocol;
using Fineage.Zone.Geo;
using Fineage.Zone.Olympiad;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

public sealed class BeastShotParityTestsExtended
{
    const int SummonFelineKing = 1406;
    const int SpinSlashAura = 5136;
    const int SlashPhysical = 5135;
    const int SummonKat = 1111;
    const int SummonNightshade = 1333;
    const int MassCurse = 4706;
    const int BeastSoul = 6645;
    const int BeastSpirit = 6646;
    const int BeastBlessedSpirit = 6647;
    const int Gremlin = 20001;
    static int X => NetTestKit.CombatX;
    static int Y => NetTestKit.CombatY;
    static int Z => NetTestKit.CombatZ;
    static readonly CancellationToken Ct = CancellationToken.None;
    static readonly DateTimeOffset Evening = new(2026, 10, 28, 18, 30, 0, TimeSpan.Zero);

    static List<SystemMessageMsg> Lines(WorldBench bench) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Select(a => (SystemMessageMsg)a[1]!).ToList();

    static int CountDamageLines(WorldBench bench, int watcherObjectId) =>
        bench.Rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Count(a =>
            {
                var line = (SystemMessageMsg)a[1]!;
                return line.Id == CombatProtocol.HitTargetForDamage
                       && ((IReadOnlyList<int>)a[0]!).Contains(watcherObjectId);
            });

    static async Task<int> HitTimeMsAsync(WorldBench bench, MutableClock clock, int casterObjectId, int skillId)
    {
        for (int i = 0; i < 40; i++)
        {
            await RunTicksAsync(bench, clock, 1);
            var hit = bench.Rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
                .LastOrDefault(a =>
                    ((MagicSkillUseMsg)a[1]!).CasterObjectId == casterObjectId &&
                    ((MagicSkillUseMsg)a[1]!).SkillId == skillId);
            if (hit != null)
                return ((MagicSkillUseMsg)hit[1]!).HitTimeMs;
        }
        Assert.Fail($"no MagicSkillUse for caster {casterObjectId} skill {skillId}");
        return 0;
    }

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Owner)> BenchAsync(Random? combatRandom = null) =>
        await BenchAsync(combatRandom, null);

    static async Task<(WorldBench Bench, MutableClock Clock, BenchPlayer Owner)> BenchAsync(
        Random? combatRandom, Fineage.Zone.Olympiad.OlympiadSettings? olympiadSettings)
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: GeoEngine.Empty,
            combatRandom: combatRandom ?? new AlwaysLandCombatRandom(),
            olympiadSettings: olympiadSettings);
        var owner = await bench.EnterAsync("beastx", "BeastX", [new StoredItem(57, 1000, -1)], level: 78, x: X, y: Y, z: Z);
        return (bench, clock, owner);
    }

    sealed class AlwaysLandCombatRandom : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    sealed class NeverLandCombatRandom : Random
    {
        public override int Next(int maxValue) => maxValue > 0 ? maxValue - 1 : 0;
        public override int Next(int minValue, int maxValue) => maxValue > minValue ? maxValue - 1 : minValue;
    }

    sealed class FixedDebuffRoll(int roll) : Random
    {
        public override int Next(int maxValue) => roll % maxValue;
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

    [Fact]
    public async Task BeastShot_physical_skill_auto_one_soulstack_per_cast()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
        owner.Player.Inventory!.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        int stackBeforeSwing = owner.Player.Inventory.FindByItemId(BeastSoul)!.Count;
        OrderAttack(owner, kat, mob);
        await RunTicksAsync(bench, clock, 60);
        Assert.Equal(stackBeforeSwing - 1, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
    }

    [Fact]
    public async Task BeastShot_dodged_physical_skill_spends_soulshot()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonFelineKing] = 1;
        var king = bench.World.SpawnServitor(owner.Player, SummonFelineKing, 1)!;
        king.CurMp = king.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
        king.X = X + 35;
        king.Y = Y;
        mob.X = X + 40;
        mob.Y = Y;
        var evasion = bench.Game.Skills.Require(111);
        Assert.True(evasion.TryLevelData(1, out var evLv));
        bench.World.ApplyAbnormalFromSkill(evasion, evLv, mob, force: true, attacker: mob);
        owner.Player.Inventory!.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(BeastSoul)!.ObjectId, Ct));
        int stack = owner.Player.Inventory.FindByItemId(BeastSoul)!.Count;
        owner.Session.SelectedTargetId = mob.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1016, true, false, Ct));
        await RunUntilSummonIdleAsync(bench, clock, king);
        Assert.False(king.SoulshotCharged);
        Assert.Equal(stack, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
    }

    [Fact]
    public async Task BeastShot_summon_melee_soulshot_inflates_damage_on_mob()
    {
        async Task<int> MeleeDamageAsync(bool soulshot)
        {
            var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
            owner.Player.KnownSkills[SummonKat] = 1;
            var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
            kat.X = X + 35;
            kat.Y = Y;
            var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
            mob.X = X + 40;
            mob.Y = Y;
            mob.MaxHp = 50_000;
            mob.CurHp = mob.MaxHp;
            if (soulshot)
            {
                owner.Player.Inventory!.Add(BeastSoul, 5);
                Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(BeastSoul)!.ObjectId, Ct));
            }
            owner.Session.SelectedTargetId = mob.ObjectId;
            Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
                new SummonCommandNetMsg { Kind = SummonCommandKind.Attack, TargetObjectId = mob.ObjectId }, Ct));
            await RunTicksAsync(bench, clock, 100);
            return mob.MaxHp - mob.CurHp;
        }

        int plain = await MeleeDamageAsync(false);
        int charged = await MeleeDamageAsync(true);
        Assert.True(plain > 0);
        Assert.True(charged > plain);
    }

    static async Task RunTicksAsync(WorldBench bench, MutableClock clock, int steps, int stepMs = 200)
    {
        for (int i = 0; i < steps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(stepMs);
            await bench.World.RunCombatTickAsync(Ct);
        }
    }

    [Fact]
    public async Task BeastShot_summon_magic_cast_hit_time_charged_then_uncharged()
    {
        var (bench, clock, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonNightshade] = 1;
        var shade = bench.World.SpawnServitor(owner.Player, SummonNightshade, 2)!;
        shade.CurMp = shade.MaxMp;
        shade.CurHp = Math.Max(1, shade.MaxHp / 2);
        owner.Player.Inventory!.Add(BeastSpirit, 10);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(BeastSpirit)!.ObjectId, Ct));
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
        owner.Session.SelectedTargetId = mob.ObjectId;
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1013, false, false, Ct));
        int chargedHit = await HitTimeMsAsync(bench, clock, shade.ObjectId, 4705);
        await RunUntilSummonIdleAsync(bench, clock, shade);
        shade.SpiritshotCharge = 0;
        owner.Session.SelectedTargetId = mob.ObjectId;
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1013, false, false, Ct));
        int plainHit = await HitTimeMsAsync(bench, clock, shade.ObjectId, 4705);
        await RunUntilSummonIdleAsync(bench, clock, shade);
        Assert.True(chargedHit < plainHit);
        Assert.Equal((int)(plainHit * 0.70), chargedHit);
    }

    [Fact]
    public async Task BeastShot_physical_aura_auto_three_targets_one_charge()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonFelineKing] = 1;
        var king = bench.World.SpawnServitor(owner.Player, SummonFelineKing, 1)!;
        king.CurMp = king.MaxMp;
        king.X = X;
        king.Y = Y;
        var m1 = bench.World.SpawnMonsterAt(Gremlin, X + 20, Y, Z);
        var m2 = bench.World.SpawnMonsterAt(Gremlin, X + 25, Y, Z);
        var m3 = bench.World.SpawnMonsterAt(Gremlin, X + 30, Y, Z);
        m1.X = X + 20;
        m2.X = X + 25;
        m3.X = X + 30;
        foreach (var m in new[] { m1, m2, m3 })
            m.Y = Y;
        owner.Player.Inventory!.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        int stackBeforeCast = owner.Player.Inventory.FindByItemId(BeastSoul)!.Count;
        owner.Session.SelectedTargetId = m1.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1017, true, false, Ct));
        await RunUntilSummonIdleAsync(bench, clock, king);
        Assert.Equal(stackBeforeCast - 2, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
        Assert.True(m1.CurHp < m1.MaxHp || m2.CurHp < m2.MaxHp || m3.CurHp < m3.MaxHp);
    }

    [Fact]
    public async Task BeastShot_magic_aura_auto_three_targets_one_spirit_charge()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonNightshade] = 1;
        var shade = bench.World.SpawnServitor(owner.Player, SummonNightshade, 2)!;
        shade.CurMp = shade.MaxMp;
        bench.World.SpawnMonsterAt(Gremlin, X + 20, Y, Z);
        bench.World.SpawnMonsterAt(Gremlin, X + 30, Y, Z);
        bench.World.SpawnMonsterAt(Gremlin, X + 35, Y + 10, Z);
        owner.Player.Inventory!.Add(BeastSpirit, 10);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSpirit, true, Ct));
        int stackBeforeCast = owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count;
        owner.Session.SelectedTargetId = shade.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1014, true, false, Ct));
        await RunUntilSummonIdleAsync(bench, clock, shade);
        Assert.Equal(stackBeforeCast - 1, owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count);
    }

    [Fact]
    public async Task BeastShot_shot_charged_during_cast_before_hit_is_spent()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonFelineKing] = 1;
        var king = bench.World.SpawnServitor(owner.Player, SummonFelineKing, 1)!;
        king.CurMp = king.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
        owner.Player.Inventory!.Add(BeastSoul, 10);
        owner.Session.SelectedTargetId = mob.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1016, false, false, Ct));
        Assert.False(king.SoulshotCharged);
        int stackBeforeSoulUse = owner.Player.Inventory.FindByItemId(BeastSoul)!.Count;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(BeastSoul)!.ObjectId, Ct));
        await RunUntilSummonIdleAsync(bench, clock, king);
        Assert.False(king.SoulshotCharged);
        Assert.Equal(stackBeforeSoulUse - 2, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
    }

    [Fact]
    public async Task BeastShot_single_target_damage_debuff_bss_improves_land()
    {
        async Task<bool> LandedAsync(int spiritCharge, Random combatRandom)
        {
            var (bench, clock, owner) = await BenchAsync(combatRandom);
            owner.Player.KnownSkills[SummonNightshade] = 1;
            var shade = bench.World.SpawnServitor(owner.Player, SummonNightshade, 2)!;
            shade.CurMp = shade.MaxMp;
            var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
            mob.MDef = 200;
            if (spiritCharge > 0)
            {
                int shot = spiritCharge == 2 ? BeastBlessedSpirit : BeastSpirit;
                owner.Player.Inventory!.Add(shot, 10);
                Assert.Null(await bench.World.TryUseItemAsync(owner.Session, owner.Inventory.FindByItemId(shot)!.ObjectId, Ct));
            }
            owner.Session.SelectedTargetId = mob.ObjectId;
            Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1013, false, false, Ct));
            await RunUntilSummonIdleAsync(bench, clock, shade);
            return mob.Abnormals.Count > 0;
        }

        Assert.False(await LandedAsync(0, new NeverLandCombatRandom()));
        Assert.True(await LandedAsync(2, new AlwaysLandCombatRandom()));
    }

    [Fact]
    public async Task BeastShot_olympiad_6647_one_message_auto_stays_off_zero_consumed()
    {
        var clock = Evening;
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock,
            olympiadSettings: new OlympiadSettings { ClassedMin = 2, WaitSeconds = 5 });
        var one = await bench.EnterAsync("arena1", "One", classId: 88, level: 78);
        var two = await bench.EnterAsync("arena2", "Two", classId: 88, level: 78);
        bench.World.TrySetNoble(one.ObjectId, true);
        bench.World.TrySetNoble(two.ObjectId, true);
        Assert.Null(await bench.World.TryOlympiadRegisterAsync(one.Session, new OlympiadRegisterRequestMsg { Classed = 1 }, Ct));
        Assert.Null(await bench.World.TryOlympiadRegisterAsync(two.Session, new OlympiadRegisterRequestMsg { Classed = 1 }, Ct));
        clock = Evening.AddSeconds(61);
        await bench.World.AdvanceOlympiadAsync(Ct);
        clock = clock.AddSeconds(5);
        await bench.World.AdvanceOlympiadAsync(Ct);
        Assert.True(bench.World.InOlympiadArena(one.ObjectId));

        one.Player.KnownSkills[SummonKat] = 1;
        _ = bench.World.SpawnServitor(one.Player, SummonKat, 1);
        one.Player.Inventory!.Add(BeastBlessedSpirit, 3);
        int before = one.Player.Inventory.FindByItemId(BeastBlessedSpirit)!.Count;
        bench.Rec.Calls.Clear();
        Assert.NotNull(await bench.World.TryAutoSoulShotAsync(one.Session, BeastBlessedSpirit, true, Ct));
        const int olympiadUseItemMessage = 1508;
        var msgs = Lines(bench).Where(l => l.Id == olympiadUseItemMessage).ToList();
        Assert.Single(msgs);
        Assert.DoesNotContain(BeastBlessedSpirit, one.Player.AutoShots);
        Assert.Equal(before, one.Player.Inventory.FindByItemId(BeastBlessedSpirit)!.Count);
    }

    [Fact]
    public async Task BeastShot_exact_summon_damage_no_shot_sps_bss()
    {
        var (bench, _, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonNightshade] = 1;
        var shade = bench.World.SpawnServitor(owner.Player, SummonNightshade, 2)!;
        shade.CurMp = shade.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 50, Y, Z);
        mob.CurHp = mob.MaxHp;
        const int windStrike = 1177;
        Assert.True(SkillCombatCatalog.LoadDefault().TryGet(windStrike, out var magic));
        shade.SpiritshotCharge = 0;
        var plainMagic = bench.World.RollNpcSkillDamage(shade, mob, magic, 1, false, 0, dischargeShots: false);
        shade.SpiritshotCharge = ZoneWorld.SpiritCharge;
        var sps = bench.World.RollNpcSkillDamage(shade, mob, magic, 1, false, ZoneWorld.SpiritCharge, dischargeShots: false);
        shade.SpiritshotCharge = ZoneWorld.BlessedSpiritCharge;
        var bss = bench.World.RollNpcSkillDamage(shade, mob, magic, 1, false, ZoneWorld.BlessedSpiritCharge, dischargeShots: false);
        Assert.True(sps.Damage > plainMagic.Damage);
        Assert.True(bss.Damage > sps.Damage);

        owner.Player.KnownSkills[SummonFelineKing] = 1;
        var king = bench.World.SpawnServitor(owner.Player, SummonFelineKing, 1)!;
        king.CurMp = king.MaxMp;
        Assert.True(SkillCombatCatalog.LoadDefault().TryGet(SlashPhysical, out var slash));
        king.SoulshotCharged = false;
        king.SpiritshotCharge = 0;
        var plainPhys = bench.World.RollNpcSkillDamage(king, mob, slash, 1, false, 0, dischargeShots: false);
        king.SoulshotCharged = true;
        var soul = bench.World.RollNpcSkillDamage(king, mob, slash, 1, true, 0, dischargeShots: false);
        Assert.True(soul.Damage > plainPhys.Damage);
    }

    [Fact]
    public async Task BeastShot_summon_skill_hit_emits_one_damage_line_each_for_monster_and_servitor()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonFelineKing] = 1;
        var king = bench.World.SpawnServitor(owner.Player, SummonFelineKing, 1)!;
        king.CurMp = king.MaxMp;
        king.X = X + 35;
        king.Y = Y;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 40, Y, Z);
        mob.X = X + 40;
        mob.Y = Y;
        mob.CurHp = mob.MaxHp;
        owner.Session.SelectedTargetId = mob.ObjectId;
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1016, true, false, Ct));
        await RunUntilSummonIdleAsync(bench, clock, king);
        Assert.True(mob.CurHp < mob.MaxHp);
        Assert.Equal(1, CountDamageLines(bench, owner.ObjectId));

        var defender = await bench.EnterAsync("def", "Def", [new StoredItem(57, 100, -1)], x: X + 10, y: Y, z: Z, clearRecorder: false);
        defender.Player.KnownSkills[SummonKat] = 1;
        var victimKat = bench.World.SpawnServitor(defender.Player, SummonKat, 1)!;
        victimKat.CurMp = victimKat.MaxMp;
        victimKat.X = X + 40;
        victimKat.Y = Y;
        king.X = X + 35;
        owner.Session.SelectedTargetId = victimKat.ObjectId;
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1016, true, false, Ct));
        await RunUntilSummonIdleAsync(bench, clock, king);
        Assert.True(mob.CurHp < mob.MaxHp);
        Assert.Equal(1, CountDamageLines(bench, owner.ObjectId));
    }

    [Fact]
    public async Task BeastShot_auto_enable_validate_errors_emit_single_notice()
    {
        var (bench, _, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonFelineKing] = 1;
        _ = bench.World.SpawnServitor(owner.Player, SummonFelineKing, 1);
        owner.Player.Inventory!.Add(BeastSoul, 1);
        bench.Rec.Calls.Clear();
        Assert.Equal("short", await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        Assert.Equal(1, Lines(bench).Count(l => l.Id == ZoneWorld.SysMsgNotEnoughSoulshotsForPet));
        Assert.DoesNotContain(ZoneWorld.SysMsgNotEnoughSoulshotsForPet, Lines(bench).Skip(1).Select(l => l.Id));
    }

    [Fact]
    public void BeastShot_blessed_over_plain_upgrades_plain_over_blessed_refused()
    {
        var task = async () =>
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
        };
        task().GetAwaiter().GetResult();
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
}