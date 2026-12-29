using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Inventory;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Xunit;

using Fineage.Net.Host;

namespace Fineage.Zone.Tests;

/// <summary>Beast soulshot / spiritshot on pets and servitors (aCis / Mobius, #1509).</summary>
public sealed class BeastShotParityTests
{
    const int SummonKat = 1111;
    const int SummonBigBoom = 301;
    const int SummonSeraphim = 1332;
    const int SummonNightshade = 1333;
    const int BeastSoul = 6645;
    const int BeastSpirit = 6646;
    const int BeastBlessedSpirit = 6647;
    const int WolfCollar = 2375;
    const int Gremlin = 20001;
    const int BoomAttack = 4139;
    const int PlayerSoul = 1835;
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
        var owner = await bench.EnterAsync("beast", "Beast", [new StoredItem(57, 1000, -1)], level: 45, x: X, y: Y, z: Z);
        return (bench, clock, owner);
    }

    static async Task RunTicksAsync(WorldBench bench, MutableClock clock, int steps, int stepMs = 200)
    {
        for (int i = 0; i < steps; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(stepMs);
            await bench.World.RunCombatTickAsync(Ct);
        }
    }

    static async Task RunUntilSummonIdleAsync(WorldBench bench, MutableClock clock, ZoneEntity summon, int max = 300)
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

        Assert.Fail($"summon did not finish skill (pending={summon.Summon!.PendingSkillId})");
    }

    static int ShotObj(BenchPlayer owner, int itemId) => owner.Inventory.FindByItemId(itemId)!.ObjectId;

    static void OrderAttack(BenchPlayer owner, ZoneEntity summon, ZoneEntity mob)
    {
        owner.Session.SelectedTargetId = mob.ObjectId;
        summon.Summon!.TargetId = mob.ObjectId;
        summon.Summon.Following = false;
        summon.Summon.StartFollow = false;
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

    [Fact]
    public async Task BeastShot_servitor_auto_soulshot_charges_kat_consumes_one_not_player()
    {
        var (bench, _, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        owner.Player.Inventory!.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        Assert.True(kat.SoulshotCharged);
        Assert.False(owner.Player.SoulshotCharged);
        Assert.Equal(9, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
    }

    [Fact]
    public async Task BeastShot_pet_ss_count_one_at_39_two_at_40()
    {
        var (bench, _, owner) = await BenchAsync();
        owner.Player.Inventory!.Add(WolfCollar, 1);
        owner.Player.Inventory.Add(BeastSoul, 20);
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, WolfCollar), Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var pet = bench.World.SummonOfOnStep(owner.Player)!;
        var template = bench.World.Pets.ByItem(WolfCollar)!;
        bench.World.AddPetExp(owner.Player, template.ExpForLevel(39) - pet.Summon!.Pet!.Exp);
        pet = bench.World.SummonOfOnStep(owner.Player)!;
        Assert.Equal(39, pet.Level);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSoul), Ct));
        Assert.Equal(19, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
        pet.SoulshotCharged = false;
        bench.World.AddPetExp(owner.Player, template.ExpForLevel(40) - pet.Summon!.Pet!.Exp);
        pet = bench.World.SummonOfOnStep(owner.Player)!;
        Assert.Equal(40, pet.Level);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSoul), Ct));
        Assert.Equal(17, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
    }

    [Fact]
    public async Task BeastShot_missing_servitor_ssCount_refuses_without_consume()
    {
        var (bench, _, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonBigBoom] = 1;
        var boom = bench.World.SpawnServitor(owner.Player, SummonBigBoom, 1)!; // npc 14702: no ssCount in data
        owner.Player.Inventory!.Add(BeastSoul, 5);
        int before = owner.Player.Inventory.FindByItemId(BeastSoul)!.Count;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSoul), Ct));
        Assert.Equal(before, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
        Assert.False(boom.SoulshotCharged);
    }

    [Fact]
    public async Task BeastShot_magic_skill_auto_spends_one_beast_spirit_per_cast()
    {
        var (bench, clock, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonNightshade] = 1;
        var shade = bench.World.SpawnServitor(owner.Player, SummonNightshade, 2)!;
        shade.CurMp = shade.MaxMp;
        shade.CurHp = Math.Max(1, shade.MaxHp / 2);
        owner.Player.Inventory!.Add(BeastSpirit, 5);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSpirit, true, Ct));
        int stack = owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count;
        owner.Session.SelectedTargetId = shade.ObjectId;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1015, false, false, Ct));
        await RunUntilSummonIdleAsync(bench, clock, shade);
        Assert.True(owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count < stack);
        Assert.Contains(BeastSpirit, owner.Player.AutoShots);
    }

    [Fact]
    public async Task BeastShot_summon_buff_clears_spiritshot_after_effect()
    {
        var (bench, clock, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonSeraphim] = 1;
        var seraph = bench.World.SpawnServitor(owner.Player, SummonSeraphim, 1)!;
        seraph.CurMp = seraph.MaxMp;
        owner.Player.Inventory!.Add(BeastSpirit, 10);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSpirit), Ct));
        Assert.Equal(1, seraph.SpiritshotCharge);
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1007, false, false, Ct));
        await RunUntilSummonIdleAsync(bench, clock, seraph);
        Assert.Equal(0, seraph.SpiritshotCharge);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task BeastShot_summon_heal_amount_matches_acis_for_spirit_charge(int spiritCharge)
    {
        var (bench, clock, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonNightshade] = 1;
        var shade = bench.World.SpawnServitor(owner.Player, SummonNightshade, 2)!;
        shade.CurMp = shade.MaxMp;
        shade.CurHp = Math.Max(1, shade.MaxHp / 3);
        int hp0 = shade.CurHp;
        owner.Session.SelectedTargetId = shade.ObjectId;
        if (spiritCharge > 0)
        {
            int shot = spiritCharge == 2 ? BeastBlessedSpirit : BeastSpirit;
            owner.Player.Inventory!.Add(shot, 10);
            Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, shot), Ct));
            Assert.Equal(spiritCharge, shade.SpiritshotCharge);
        }

        const int healSkill = 4707;
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, 1015, false, false, Ct));
        await RunUntilSummonIdleAsync(bench, clock, shade);

        var template = bench.Game.Skills.Require(healSkill);
        template.TryLevelData(1, out var levelData);
        Assert.True(SkillEffectCatalog.LoadDefault().TryGet(healSkill, out var healEffects));
        double power = healEffects!.First(e => e.Name.Equals("Heal", StringComparison.OrdinalIgnoreCase)).PowerAt(1);
        int mpLaunch = bench.World.SkillMpLaunchCost(shade, template, levelData);
        double expected = ZoneCombat.AcisHealPowerBeforeTargetEffectiveness(
            power, healStatic: false, spiritCharge,
            casterIsMageClass: false, casterIsSummon: true, casterIsNpc: false,
            Math.Max(0, shade.MAtk), mpLaunch);
        int gain = bench.World.HealedAmount(shade, (int)expected);
        Assert.Equal(hp0 + gain, shade.CurHp);
        Assert.Equal(0, shade.SpiritshotCharge);
    }

    [Fact]
    public async Task BeastShot_auto_recharge_short_stack_emits_1434_not_1700_or_1701()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.Inventory!.Add(WolfCollar, 1);
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, WolfCollar), Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var wolf = bench.World.SummonOfOnStep(owner.Player)!;
        var template = bench.World.Pets.ByItem(WolfCollar)!;
        bench.World.AddPetExp(owner.Player, template.ExpForLevel(40) - wolf.Summon!.Pet!.Exp);
        wolf = bench.World.SummonOfOnStep(owner.Player)!;
        owner.Player.Inventory!.Add(BeastSoul, 3);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        Assert.True(wolf.SoulshotCharged);
        Assert.Equal(1, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
        Assert.Contains(BeastSoul, owner.Player.AutoShots);
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        OrderAttack(owner, wolf, mob);
        bench.Rec.Calls.Clear();
        await RunTicksAsync(bench, clock, 60);
        var ids = Lines(bench).Select(l => l.Id).ToList();
        Assert.DoesNotContain(BeastSoul, owner.Player.AutoShots);
        Assert.Contains(ZoneWorld.SysMsgAutoShotOff, ids);
        Assert.DoesNotContain(ZoneWorld.SysMsgNotEnoughSoulshotsForPet, ids);
        Assert.DoesNotContain(ZoneWorld.SysMsgNotEnoughSpiritshotsForPet, ids);
    }

    [Fact]
    public async Task BeastShot_manual_short_emits_1701_soul_and_1700_spirit()
    {
        var (bench, _, owner) = await BenchAsync();
        owner.Player.Inventory!.Add(WolfCollar, 1);
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, WolfCollar), Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var wolf = bench.World.SummonOfOnStep(owner.Player)!;
        var template = bench.World.Pets.ByItem(WolfCollar)!;
        bench.World.AddPetExp(owner.Player, template.ExpForLevel(40) - wolf.Summon!.Pet!.Exp);
        wolf = bench.World.SummonOfOnStep(owner.Player)!;
        Assert.Equal(40, wolf.Level);

        owner.Player.Inventory.Add(BeastSoul, 1);
        wolf.SoulshotCharged = false;
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSoul), Ct));
        Assert.Equal(ZoneWorld.SysMsgNotEnoughSoulshotsForPet, Lines(bench).Last().Id);

        owner.Player.Inventory.Add(BeastSpirit, 1);
        wolf.SpiritshotCharge = 0;
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSpirit), Ct));
        Assert.Equal(ZoneWorld.SysMsgNotEnoughSpiritshotsForPet, Lines(bench).Last().Id);
    }

    [Fact]
    public async Task BeastShot_turning_auto_on_without_stock_emits_1701_and_auto_off()
    {
        var (bench, _, owner) = await BenchAsync();
        owner.Player.Inventory!.Add(WolfCollar, 1);
        owner.Player.CastingUntilMs = 0;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, WolfCollar), Ct));
        bench.World.ResolvePendingHitNow(owner.Player);
        var template = bench.World.Pets.ByItem(WolfCollar)!;
        bench.World.AddPetExp(owner.Player, template.ExpForLevel(40) - bench.World.SummonOfOnStep(owner.Player)!.Summon!.Pet!.Exp);
        owner.Player.Inventory.Add(BeastSoul, 1);
        bench.Rec.Calls.Clear();
        Assert.NotNull(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        Assert.DoesNotContain(BeastSoul, owner.Player.AutoShots);
        var ids = Lines(bench).Select(l => l.Id).ToList();
        Assert.Contains(ZoneWorld.SysMsgNotEnoughSoulshotsForPet, ids);
        Assert.DoesNotContain(ZoneWorld.SysMsgAutoShotOn, ids);
    }

    [Fact]
    public async Task BeastShot_auto_with_no_bag_stack_removes_auto_without_1434()
    {
        var (bench, clock, owner) = await BenchAsync(new AlwaysLandCombatRandom());
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        owner.Player.AutoShots.Add(BeastSoul);
        kat.SoulshotCharged = true;
        OrderAttack(owner, kat, mob);
        bench.Rec.Calls.Clear();
        await RunTicksAsync(bench, clock, 40);
        Assert.DoesNotContain(BeastSoul, owner.Player.AutoShots);
        Assert.DoesNotContain(Lines(bench), l => l.Id == ZoneWorld.SysMsgAutoShotOff);
    }

    [Fact]
    public async Task BeastShot_melee_miss_keeps_soulshot_charge()
    {
        var (bench, clock, owner) = await BenchAsync(new NeverLandCombatRandom());
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        owner.Player.Inventory!.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSoul), Ct));
        int stack = owner.Player.Inventory.FindByItemId(BeastSoul)!.Count;
        OrderAttack(owner, kat, mob);
        bench.Rec.Calls.Clear();
        await RunTicksAsync(bench, clock, 50);
        Assert.True(kat.SoulshotCharged);
        Assert.Equal(stack, owner.Player.Inventory.FindByItemId(BeastSoul)!.Count);
    }

    [Fact]
    public async Task BeastShot_aborted_summon_cast_keeps_spiritshot()
    {
        var (bench, clock, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonBigBoom] = 1;
        var boom = bench.World.SpawnServitor(owner.Player, SummonBigBoom, 1)!;
        boom.CurMp = boom.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        owner.Player.Inventory!.Add(BeastSpirit, 5);
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSpirit), Ct));
        int spirit = boom.SpiritshotCharge;
        int stack = owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count;
        owner.Session.SelectedTargetId = mob.ObjectId;
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.UseSkill, SkillId = BoomAttack, TargetObjectId = mob.ObjectId }, Ct));
        bench.World.AbortCastWithoutNotify(boom);
        Assert.Equal(spirit, boom.SpiritshotCharge);
        Assert.Equal(stack, owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count);
        await RunTicksAsync(bench, clock, 5);
    }

    [Fact]
    public async Task BeastShot_summon_death_and_unsummon_clears_auto_1434_new_summon_uncharged()
    {
        var (bench, _, owner) = await BenchAsync();
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        owner.Player.Inventory!.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        bench.Rec.Calls.Clear();
        bench.World.KillSummon(kat);
        Assert.DoesNotContain(BeastSoul, owner.Player.AutoShots);
        Assert.Contains(Lines(bench), l => l.Id == ZoneWorld.SysMsgAutoShotOff);

        owner.Player.Inventory.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySummonCommandAsync(owner.Session,
            new SummonCommandNetMsg { Kind = SummonCommandKind.Unsummon }, Ct));
        Assert.DoesNotContain(BeastSoul, owner.Player.AutoShots);
        Assert.Contains(Lines(bench), l => l.Id == ZoneWorld.SysMsgAutoShotOff);
        var kat3 = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        Assert.False(kat3.SoulshotCharged);
    }

    [Fact]
    public async Task BeastShot_player_and_summon_shots_stay_independent()
    {
        var (bench, clock, owner) = await BenchAsync();
        var bag = owner.Player.Inventory!;
        if (bag.GetEquipped(PaperdollSlot.RHand)?.Template.Soulshots is not > 0)
            bag.Equip(bag.Add(219));
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        int perPlayer = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Soulshots;
        bag.Add(PlayerSoul, perPlayer * 4);
        bag.Add(BeastSoul, 10);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, PlayerSoul, true, Ct));
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSoul, true, Ct));
        Assert.True(owner.Player.SoulshotCharged);
        Assert.True(kat.SoulshotCharged);
        int playerLeft = bag.FindByItemId(PlayerSoul)!.Count;
        int beastLeft = bag.FindByItemId(BeastSoul)!.Count;

        bench.World.DischargeSoulshot(owner.Player);
        Assert.True(owner.Player.SoulshotCharged);
        Assert.True(kat.SoulshotCharged);
        Assert.True(bag.FindByItemId(PlayerSoul)!.Count < playerLeft);
        Assert.Equal(beastLeft, bag.FindByItemId(BeastSoul)!.Count);

        var mob = bench.World.SpawnMonsterAt(Gremlin, X + 80, Y, Z);
        OrderAttack(owner, kat, mob);
        await RunTicksAsync(bench, clock, 40);
        Assert.True(owner.Player.SoulshotCharged);
        Assert.True(bag.FindByItemId(PlayerSoul)!.Count < playerLeft);
        int beastAfterKatSwing = bag.FindByItemId(BeastSoul)!.Count;
        Assert.True(beastAfterKatSwing < beastLeft);
        kat.SoulshotCharged = false;
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSoul), Ct));
        Assert.True(owner.Player.SoulshotCharged);
        Assert.True(kat.SoulshotCharged);
        Assert.True(bag.FindByItemId(BeastSoul)!.Count < beastAfterKatSwing);
    }

    [Fact]
    public async Task BeastShot_observer_sees_magic_skill_use_2033_on_summon_when_charged()
    {
        var (bench, _, owner) = await BenchAsync();
        await bench.EnterAsync("watch", "Watch", [new StoredItem(57, 100, -1)], x: X + 60, y: Y, z: Z, clearRecorder: false);
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        owner.Player.Inventory!.Add(BeastSoul, 5);
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TryUseItemAsync(owner.Session, ShotObj(owner, BeastSoul), Ct));
        Assert.Contains(bench.Rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse)),
            a => ((MagicSkillUseMsg)a[1]!).CasterObjectId == kat.ObjectId && ((MagicSkillUseMsg)a[1]!).SkillId == 2033);
    }
}