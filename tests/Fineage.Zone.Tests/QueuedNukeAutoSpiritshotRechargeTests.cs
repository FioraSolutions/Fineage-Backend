using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// Regression for #1531: auto SPS/BSS recharge must complete before the next magic cast (queue, manual spam, summon orders).
/// </summary>
[Trait("Category", "Integration")]
public sealed class QueuedNukeAutoSpiritshotRechargeTests
{
    const int MobId = 9_301_531;
    const int DeathSpike = 1148;
    const int NoGradeSpiritshot = 2509;
    const int SummonNightshade = 1333;
    const int BeastSpirit = 6646;
    const int Gremlin = 20001;
    const int ActionDebuff1 = 1013;
    const int ActionDebuff2 = 1014;
    const int BenchX = 46045, BenchY = 41251, BenchZ = -3440;
    static readonly CancellationToken Ct = CancellationToken.None;

    static SpawnCatalog Map() =>
        SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["queued-nuke-1531"] = new("queued-nuke-1531", true,
            [
                new SpawnNpcDefinition(MobId, 90_301, "Gremlin", NetTestKit.ElfX + 30, NetTestKit.ElfY, NetTestKit.ElfZ,
                    0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0,
                    Clans: [], Lethalable: true, MDef: 30, MAtk: 10)
            ])
        });

    sealed class AlwaysHit : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
    }

    static int ExpectedPlayerMagicHitMs(ZoneWorld world, ZoneEntity player, SkillDefinition template, int level, bool spiritCharged) =>
        MagicHitMs(world.PlayerStats(player).MAtkSpd, world.PlayerStats(player).PAtkSpd, template, level, spiritCharged);

    static int ExpectedSummonMagicHitMs(ZoneWorld world, ZoneEntity summon, SkillDefinition template, int level, bool spiritCharged) =>
        MagicHitMs(world.NpcMAtkSpd(summon), summon.PAtkSpd > 0 ? summon.PAtkSpd : ZoneCombat.DefaultNpcPAtkSpd, template, level, spiritCharged);

    static int MagicHitMs(int mAtkSpd, int pAtkSpd, SkillDefinition template, int level, bool spiritCharged) =>
        ZoneCombat.AcisPlayerSkillCastTimes(
            template.HitTimeMsAt(level),
            template.CoolTimeMsAt(level),
            magic: template.MagicType == 1,
            mAtkSpd,
            pAtkSpd,
            spiritshotChargedAtCastStart: spiritCharged && template.MagicType == 1,
            template.StaticHitTime,
            effectWhileCasting: false).HitMs;

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> MageWithAutoSpiritAsync()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, Map(), "queued-nuke-1531",
            combatRandom: new AlwaysHit());
        var (session, player) = await kit.EnterAsync(classId: 25, race: 1, level: 70);
        player.KnownSkills[DeathSpike] = 1;
        player.Inventory!.Add(2508, 10);
        player.CurMp = player.MaxMp = 5000;
        var bag = player.Inventory!;
        if (bag.GetEquipped(PaperdollSlot.RHand)?.Template.Spiritshots is not > 0)
            bag.Equip(bag.Add(99));
        int per = bag.GetEquipped(PaperdollSlot.RHand)!.Template.Spiritshots;
        bag.Add(NoGradeSpiritshot, per * 30);
        Assert.Null(await kit.World.TryAutoSoulShotAsync(session, NoGradeSpiritshot, true, CancellationToken.None));
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        await kit.World.RunPlayerCombatTickAsync(Ct);
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobId, CancellationToken.None));
        return (kit, session, player, rec);
    }

    static List<MagicSkillUseMsg> DeathSpikeCasts(NetBridgeRecorder rec) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
            .Select(a => (MagicSkillUseMsg)a[1]!)
            .Where(m => m.SkillId == DeathSpike)
            .ToList();

    static List<MagicSkillUseMsg> SummonCasts(NetBridgeRecorder rec, int summonObjectId) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutMagicSkillUse))
            .Select(a => (MagicSkillUseMsg)a[1]!)
            .Where(m => m.CasterObjectId == summonObjectId)
            .ToList();

    /// <summary>Death Spike reuse would block the queued second cast; this test targets shot ordering only (#1531).</summary>
    static void ClearReuseForShotOrdering(ZoneEntity player, int skillId) =>
        player.SkillReuseUntilMs.Remove(skillId);

    [Fact]
    public async Task Queued_magic_nuke_second_cast_gets_spirit_cast_speed_and_recharge()
    {
        var (kit, session, player, rec) = await MageWithAutoSpiritAsync();
        var template = kit.Game.Skills.Require(DeathSpike);
        int chargedHit = ExpectedPlayerMagicHitMs(kit.World, player, template, 1, spiritCharged: true);
        int plainHit = ExpectedPlayerMagicHitMs(kit.World, player, template, 1, spiritCharged: false);
        Assert.True(chargedHit < plainHit, "fixture must distinguish charged vs uncharged hit time");

        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, Ct));
        Assert.True(player.SpiritshotCharge > 0, "spirit spent at effect, not cast start");
        Assert.Equal(0, player.Intent.PendingCastSkillId);

        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, Ct));
        Assert.Equal(DeathSpike, player.Intent.PendingCastSkillId);
        Assert.Equal(player.CastingUntilMs, player.Intent.PendingCastAtUnixMs);

        long fireQueuedAt = player.CastingUntilMs;
        ClearReuseForShotOrdering(player, DeathSpike);
        kit.AdvanceToTickCovering(fireQueuedAt);
        await kit.World.RunPlayerCombatTickAsync(Ct);

        var casts = DeathSpikeCasts(rec);
        Assert.Equal(2, casts.Count);
        Assert.Equal(chargedHit, casts[0].HitTimeMs);
        Assert.Equal(chargedHit, casts[1].HitTimeMs);
        Assert.True(casts[1].HitTimeMs < plainHit);
        Assert.True(player.SpiritshotCharge > 0, "auto-recharge before second cast hit");
        if (player.PendingHit is { DueUnixMs: var due })
        {
            kit.AdvanceToTickCovering(due);
            await kit.World.RunPlayerCombatTickAsync(Ct);
        }

        Assert.True(kit.World.TryGetEntityById(MobId, out var mob));
        Assert.True(mob.CurHp < 80_000);
        Assert.Null(player.PendingHit);
    }

    [Fact]
    public async Task Back_to_back_try_skill_after_cast_window_resolves_hit_before_cast_times()
    {
        var (kit, session, player, rec) = await MageWithAutoSpiritAsync();
        var template = kit.Game.Skills.Require(DeathSpike);
        int chargedHit = ExpectedPlayerMagicHitMs(kit.World, player, template, 1, spiritCharged: true);
        int plainHit = ExpectedPlayerMagicHitMs(kit.World, player, template, 1, spiritCharged: false);

        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, Ct));
        Assert.True(player.SpiritshotCharge > 0);

        long castEnd = player.CastingUntilMs;
        ClearReuseForShotOrdering(player, DeathSpike);
        kit.AdvanceToTickCovering(castEnd);
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, DeathSpike, MobId, Ct));
        var cast = Assert.Single(DeathSpikeCasts(rec));
        Assert.Equal(chargedHit, cast.HitTimeMs);
        Assert.True(cast.HitTimeMs < plainHit);
        Assert.NotNull(player.PendingHit);
        Assert.True(player.SpiritshotCharge > 0, "recharge before the second cast's hit");
    }

    [Fact]
    public async Task Summon_back_to_back_magic_orders_recharge_before_second_cast_start()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => clock.Now,
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysHit());
        var owner = await bench.EnterAsync(items: [new StoredItem(57, 1000, -1)], level: 45,
            x: BenchX, y: BenchY, z: BenchZ);
        owner.Player.KnownSkills[SummonNightshade] = 1;
        var shade = bench.World.SpawnServitor(owner.Player, SummonNightshade, 2)!;
        shade.CurMp = shade.MaxMp;
        var mob = bench.World.SpawnMonsterAt(Gremlin, BenchX + 40, BenchY, BenchZ);
        mob.MaxHp = mob.CurHp = 80_000;
        owner.Player.Inventory!.Add(BeastSpirit, 20);
        Assert.Null(await bench.World.TryAutoSoulShotAsync(owner.Session, BeastSpirit, true, Ct));
        Assert.True(shade.SpiritshotCharge > 0);
        int stack0 = owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count;

        var catalog = SummonCatalog.LoadDefault();
        var debuff1Row = catalog.Actions.Find(ActionDebuff1)!;
        var debuff2Row = catalog.Actions.Find(ActionDebuff2)!;
        Assert.True(catalog.Actions.TryResolve(shade.NpcId, debuff1Row, shade.Level, out int debuff1SkillId, out _));
        Assert.True(catalog.Actions.TryResolve(shade.NpcId, debuff2Row, shade.Level, out int debuff2SkillId, out int debuff2Level));
        var debuff2Template = bench.Game.Skills.Require(debuff2SkillId);
        int chargedSecondHit = ExpectedSummonMagicHitMs(bench.World, shade, debuff2Template, debuff2Level, spiritCharged: true);
        int plainSecondHit = ExpectedSummonMagicHitMs(bench.World, shade, debuff2Template, debuff2Level, spiritCharged: false);
        Assert.True(chargedSecondHit < plainSecondHit);

        owner.Session.SelectedTargetId = mob.ObjectId;
        bench.Rec.Calls.Clear();
        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, ActionDebuff1, false, false, Ct));
        long nowMs = clock.Now.ToUnixTimeMilliseconds();
        for (int i = 0; i < 60 && shade.CastingUntilMs <= nowMs; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(200);
            await bench.World.RunCombatTickAsync(Ct);
            nowMs = clock.Now.ToUnixTimeMilliseconds();
        }

        Assert.True(shade.CastingUntilMs > nowMs, "first debuff cast must start before queuing the second");
        Assert.True(shade.SpiritshotCharge > 0);

        Assert.Null(await bench.World.TrySummonActionUseAsync(owner.Session, ActionDebuff2, false, false, Ct));
        Assert.Equal(debuff2SkillId, shade.Summon!.PendingSkillId);
        shade.SkillReuseUntilMs.Remove(debuff2SkillId);

        for (int i = 0; i < 400; i++)
        {
            clock.Now = clock.Now.AddMilliseconds(200);
            await bench.World.RunCombatTickAsync(Ct);
            if (shade.Summon!.PendingSkillId == 0 && shade.CastingUntilMs <= clock.Now.ToUnixTimeMilliseconds() &&
                shade.PendingHit == null)
                break;
        }

        Assert.Equal(0, shade.Summon!.PendingSkillId);
        Assert.True(shade.SpiritshotCharge > 0);
        Assert.Equal(stack0 - 2, owner.Player.Inventory.FindByItemId(BeastSpirit)!.Count);

        var casts = SummonCasts(bench.Rec, shade.ObjectId);
        Assert.NotEmpty(casts.Where(c => c.SkillId == debuff1SkillId));
        var second = Assert.Single(casts.Where(c => c.SkillId == debuff2SkillId));
        Assert.Equal(chargedSecondHit, second.HitTimeMs);
        Assert.True(second.HitTimeMs < plainSecondHit);
    }
}