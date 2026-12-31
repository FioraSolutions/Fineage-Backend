using Fineage.Accounts;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
public sealed class ZoneAcisMdotPr3aTests
{
    const int SoulCry = 1001;
    const int SoulGuard = 1283;
    const int ContractPayment = 4140;
    const int GremlinNpcId = 20_001;
    const int MobId = 9_403_001;

    [Fact]
    public async Task Soul_cry_drains_3_mp_every_3_seconds_while_toggled()
    {
        var clock = new MutableClock();
        var (kit, _, session, player) = await EnterPlayerAsync(clock, level: 40);
        player.KnownSkills[SoulCry] = 1;
        player.MaxMp = player.CurMp = 200;

        Assert.Null(await kit.World.TrySkillUseAsync(session, SoulCry, 0, CancellationToken.None));
        Assert.Contains(player.Abnormals, a => a.Id == SoulCry);
        int afterOn = player.CurMp;

        Advance(clock, 2999);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(afterOn, player.CurMp);

        Advance(clock, 1);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(afterOn - 3, player.CurMp);
    }

    [Fact]
    public async Task Soul_guard_toggle_off_stops_mana_mdot()
    {
        var clock = new MutableClock();
        var (kit, _, session, player) = await EnterPlayerAsync(clock, level: 50);
        player.KnownSkills[SoulGuard] = 1;
        player.MaxMp = player.CurMp = 300;
        Assert.Null(await kit.World.TrySkillUseAsync(session, SoulGuard, 0, CancellationToken.None));
        Advance(clock, 3000);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        int afterTick = player.CurMp;
        Assert.Null(await kit.World.TrySkillUseAsync(session, SoulGuard, 0, CancellationToken.None));
        Advance(clock, 3000);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(afterTick, player.CurMp);
    }

    [Fact]
    public async Task Soul_cry_oom_on_tick_deactivates_with_sysmsg_140_without_draining()
    {
        var clock = new MutableClock();
        var (kit, rec, session, player) = await EnterPlayerWithBridgeAsync(clock, level: 40);
        player.KnownSkills[SoulCry] = 1;
        player.MaxMp = player.CurMp = 4;
        Assert.Null(await kit.World.TrySkillUseAsync(session, SoulCry, 0, CancellationToken.None));
        Assert.Equal(2, player.CurMp);

        Advance(clock, 3000);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.DoesNotContain(player.Abnormals, a => a.Id == SoulCry);
        Assert.Equal(2, player.CurMp);
        Assert.Contains(player.ObjectId, SystemMessages(rec, ZoneWorld.SysMsgSkillDeactivatedNoMp));
    }

    [Fact]
    public async Task Soul_cry_tick_drains_only_once_per_period_not_mobius_toggle_tick()
    {
        var clock = new MutableClock();
        var (kit, _, session, player) = await EnterPlayerAsync(clock, level: 40);
        player.KnownSkills[SoulCry] = 1;
        player.MaxMp = player.CurMp = 100;
        Assert.Null(await kit.World.TrySkillUseAsync(session, SoulCry, 0, CancellationToken.None));
        int afterOn = player.CurMp;
        Advance(clock, 3000);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(afterOn - 3, player.CurMp);
    }

    [Fact]
    public async Task Contract_payment_level2_drains_floor_3_mp_per_tick_over_3_seconds()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var me = await bench.EnterAsync(level: 76);
        var template = bench.Game.Skills.Require(ContractPayment);
        Assert.True(template.TryLevelData(2, out var level));
        me.Player.MaxMp = me.Player.CurMp = 500;
        Assert.True(bench.World.ApplyAbnormalFromSkill(template, level, me.Player, force: true));
        int mp0 = me.Player.CurMp;
        Advance(clock, 3000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(mp0 - SkillMdotCatalog.MpLossFromTick(3.3), me.Player.CurMp);
        Assert.Equal(19, FindAbnormal(me.Player, ContractPayment).MdotTicksRemaining);
    }

    [Fact]
    public async Task Toggles_do_not_persist_across_relog_but_contract_payment_mdot_does()
    {
        var clock = new MutableClock();
        var bench = Bench(clock);
        var me = await bench.EnterAsync(account: "mdot3a", name: "Mdot3aHero", level: 50);
        me.Player.KnownSkills[SoulCry] = 1;
        me.Player.MaxMp = me.Player.CurMp = 200;
        Assert.Null(await bench.World.TrySkillUseAsync(me.Session, SoulCry, 0, CancellationToken.None));
        Assert.Contains(me.Player.Abnormals, a => a.Id == SoulCry);

        var cp = bench.Game.Skills.Require(ContractPayment);
        Assert.True(cp.TryLevelData(1, out var cpLv));
        Assert.True(bench.World.ApplyAbnormalFromSkill(cp, cpLv, me.Player, force: true));
        Advance(clock, 3000);
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(19, FindAbnormal(me.Player, ContractPayment).MdotTicksRemaining);

        await bench.World.LeaveAsync(me.Session, CancellationToken.None);
        var stored = bench.Store.FindById("mdot3a", me.Session.ObjectId)!.Effects;
        Assert.NotNull(stored);
        Assert.DoesNotContain(stored!, e => e.SkillId == SoulCry);
        var cpRow = Assert.Single(stored!.Where(e => e.SkillId == ContractPayment));
        Assert.Equal(19, cpRow.MdotTicksRemaining);

        var again = await bench.EnterAsync(account: "mdot3a", name: "Mdot3aHero", level: 50);
        Assert.DoesNotContain(again.Player.Abnormals, a => a.Id == SoulCry);
        var restored = FindAbnormal(again.Player, ContractPayment);
        Assert.Equal(19, restored.MdotTicksRemaining);
        int mpBefore = again.Player.CurMp;
        Advance(clock, (int)Math.Max(1, restored.NextDotAtUnixMs - bench.Now().ToUnixTimeMilliseconds() + 1));
        await bench.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.Equal(mpBefore - 3, again.Player.CurMp);
    }

    static async Task<(NetTestKit Kit, NetBridgeRecorder Rec, ZoneSession Session, ZoneEntity Player)>
        EnterPlayerWithBridgeAsync(MutableClock clock, int level)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(Volatile.Read(ref clock.NowMs)));
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 7, level: level);
        return (kit, rec, session, player);
    }

    static async Task<(NetTestKit Kit, NetBridgeRecorder Rec, ZoneSession Session, ZoneEntity Player)>
        EnterPlayerAsync(MutableClock clock, int level)
    {
        var (kit, rec, session, player) = await EnterPlayerWithBridgeAsync(clock, level);
        return (kit, rec, session, player);
    }

    static WorldBench Bench(MutableClock clock)
    {
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobId, GremlinNpcId, "Gremlin",
                NetTestKit.ElfX + 40, NetTestKit.ElfY, NetTestKit.ElfZ, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        return new WorldBench(
            LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(Volatile.Read(ref clock.NowMs)),
            spawns: SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["mdot-pr3a"] = new("mdot-pr3a", true, npcs)
            }),
            mapId: "mdot-pr3a",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysLandRandom());
    }

    static IEnumerable<int> SystemMessages(NetBridgeRecorder rec, int id) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Where(a => ((SystemMessageMsg)a[1]!).Id == id)
            .SelectMany(a => (IReadOnlyList<int>)a[0]!);

    static void Advance(MutableClock clock, int milliseconds) =>
        Interlocked.Add(ref clock.NowMs, milliseconds);

    static ZoneAbnormalEntry FindAbnormal(ZoneEntity entity, int skillId)
    {
        var ab = entity.Abnormals.FirstOrDefault(a => a.Id == skillId);
        Assert.NotNull(ab);
        return ab!;
    }

    sealed class MutableClock
    {
        public long NowMs = 1_800_000_000_000;
    }

    sealed class AlwaysLandRandom : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }
}