using Fineage.Accounts;
using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>BE-3 (#1426): attack validation during cast, preserved <c>Forced</c> on auto-attack, skill target fanout.</summary>
public sealed class CombatCastAttackSyncTests
{
    const int MobA = 9_400_101;
    const int MobB = 9_400_102;
    const int PowerStrike = 3;
    const int SummonKat = 1111;
    const int SquiresSword = 2369;
    const int X = -90518, Y = 248260, Z = -3568;

    static SpawnCatalog TwoMobMap()
    {
        int x = NetTestKit.ElfX;
        int y = NetTestKit.ElfY;
        int z = NetTestKit.ElfZ;
        return SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
        {
            ["be3"] = new("be3", true,
            [
                new SpawnNpcDefinition(MobA, 900_101, "GremlinA", x + 40, y, z, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true),
                new SpawnNpcDefinition(MobB, 900_102, "GremlinB", x + 80, y, z, 0, true, 50_000, 1f, 1f, 60, 0, "", "Monster",
                    Level: 1, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, ClanHelpRange: 0, Clans: [],
                    Lethalable: true),
            ])
        });
    }

    [Fact]
    public async Task Plain_attack_on_white_player_is_refused_during_an_active_cast()
    {
        var (kit, session, _, other, _, _) = await NetPvpTests.SetupAsync();
        long now = kit.Now.ToUnixTimeMilliseconds();
        session.SelectedTargetId = other.ObjectId;
        Assert.True(kit.World.TryGetLivePlayer(session, out var player));
        player.CastingUntilMs = now + 60_000;

        Assert.Null(await kit.World.TryAttackAsync(session, other.ObjectId, CancellationToken.None, forced: false));
        Assert.False(player.PvpFlagged);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Plain_attack_on_own_servitor_is_refused_during_an_active_cast()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty);
        var owner = await bench.EnterAsync("tamer", "Tamer", [new StoredItem(57, 1000, -1)], x: X, y: Y, z: Z);
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        long now = clock.Now.ToUnixTimeMilliseconds();
        owner.Player.CastingUntilMs = now + 60_000;

        Assert.Null(await bench.World.TryAttackAsync(owner.Session, kat.ObjectId, default, forced: false));
        Assert.Equal(0, owner.Player.Intent.AutoAttackTargetId);
        Assert.DoesNotContain(
            bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)),
            a => ((AttackMsg)a[1]!).TargetObjectId == kat.ObjectId);
    }

    [Fact]
    public async Task A_rejected_attack_during_cast_does_not_change_the_selected_target()
    {
        var skillKit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        var (skillSession, skillPlayer) = await skillKit.EnterAsync(classId: 0, race: 0, level: 5);
        var (whiteSession, _) = await skillKit.EnterAsync(classId: 0, race: 0);
        skillPlayer.Inventory!.Equip(skillPlayer.Inventory.Add(SquiresSword));
        skillPlayer.KnownSkills[PowerStrike] = 1;
        Assert.Null(await skillKit.World.TrySelectTargetAsync(skillSession, MobA, CancellationToken.None));

        long castStart = skillKit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await skillKit.World.TrySkillUseAsync(skillSession, PowerStrike, MobB, CancellationToken.None));
        Assert.True(skillKit.World.TryGetLivePlayer(skillSession, out var caster));
        Assert.True(caster.CastingUntilMs > castStart);
        Assert.Equal(MobB, skillSession.SelectedTargetId);

        int before = skillSession.SelectedTargetId;
        Assert.Null(await skillKit.World.TryAttackAsync(skillSession, whiteSession.ObjectId, CancellationToken.None, forced: false));
        Assert.Equal(before, skillSession.SelectedTargetId);
        Assert.Equal(MobB, skillSession.SelectedTargetId);
    }

    [Fact]
    public async Task Non_forced_attack_queued_during_cast_stays_non_forced_in_intent()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[PowerStrike] = 1;
        long castStart = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(session, PowerStrike, MobB, CancellationToken.None));
        Assert.True(player.CastingUntilMs > castStart);

        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: false));
        Assert.Equal(MobA, player.Intent.AutoAttackTargetId);
        Assert.False(player.Intent.AutoAttackForced);
    }

    [Fact]
    public async Task Casting_a_skill_on_a_different_target_publishes_TargetSelected()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        var (session, player) = await kit.EnterAsync(classId: HumanClasses.Fighter, level: 5);
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[PowerStrike] = 1;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TrySkillUseAsync(session, PowerStrike, MobB, CancellationToken.None));

        Assert.Equal(MobB, session.SelectedTargetId);
        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)),
            a => Equals(a[1], MobB));
    }

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    [Fact]
    public async Task Confuse_on_a_player_forces_an_attack_on_a_white_target()
    {
        const int Madness = 1105;
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["pvp"] = new("pvp", true, [])
            }),
            "pvp",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
        kit.World.NetBridge = bridge;
        var (_, caster) = await kit.EnterAsync(classId: 0, race: 0, level: 80);
        var (victimSession, victim) = await kit.EnterAsync(classId: 0, race: 0, level: 80);
        var (whiteSession, white) = await kit.EnterAsync(classId: 0, race: 0, level: 80);
        victim.X = victimSession.X = 0;
        victim.Y = victimSession.Y = 0;
        victim.Z = victimSession.Z = 0;
        white.X = whiteSession.X = 40;
        white.Y = whiteSession.Y = 0;
        white.Z = whiteSession.Z = 0;
        white.MaxHp = white.CurHp = 100_000;
        caster.X = 5_000;
        caster.Y = 0;
        caster.Z = 0;
        victim.Knownlist.Add(white.ObjectId);
        white.Knownlist.Add(victim.ObjectId);
        kit.World.MoveAoiNow(victim.ObjectId, victim.X, victim.Y);
        kit.World.MoveAoiNow(white.ObjectId, white.X, white.Y);
        kit.World.MoveAoiNow(caster.ObjectId, caster.X, caster.Y);

        var effect = new SkillEffectCatalog.Effect("Confuse", "", 100, 1)
        {
            Extra = new Dictionary<string, string> { ["abnormalTime"] = "20", ["chance"] = "100" }
        };
        long now = kit.Now.ToUnixTimeMilliseconds();
        kit.World.ApplyConfuse(caster, victim, effect, Madness, now);

        Assert.True(victim.Intent.AutoAttackForced, "Confuse must force the swing against a white pick");
        Assert.Equal(white.ObjectId, victim.Intent.AutoAttackTargetId);
        Assert.Equal(white.ObjectId, victimSession.SelectedTargetId);

        kit.Now = kit.Now.AddMilliseconds(3_000);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)),
            a => ((AttackMsg)a[1]!).AttackerObjectId == victim.ObjectId &&
                 ((AttackMsg)a[1]!).TargetObjectId == white.ObjectId);
    }

    [Fact]
    public async Task Auto_attack_keeps_swinging_after_the_targets_pvp_flag_expires()
    {
        var (kit, session, attacker, _, victim, _) = await NetPvpTests.SetupAsync();
        victim.PvpFlagged = true;
        victim.MaxHp = victim.CurHp = 100_000;
        attacker.MaxHp = attacker.CurHp = 100_000;

        Assert.Null(await kit.World.TryAttackAsync(session, victim.ObjectId, CancellationToken.None, forced: false));
        Assert.False(attacker.Intent.AutoAttackForced, "plain attack on a flagged player is not a Ctrl click");
        Assert.Equal(victim.ObjectId, attacker.Intent.AutoAttackTargetId);

        kit.Now = kit.Now.AddMilliseconds(3_000);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        int hpAfterFirstSwing = victim.CurHp;

        victim.PvpFlagged = false;
        victim.PvpFlagUntilMs = 0;

        for (int i = 0; i < 12 && victim.CurHp >= hpAfterFirstSwing && attacker.Intent.AutoAttackTargetId == victim.ObjectId; i++)
        {
            kit.Now = kit.Now.AddMilliseconds(3_000);
            await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        }

        Assert.Equal(victim.ObjectId, attacker.Intent.AutoAttackTargetId);
        Assert.True(victim.CurHp < hpAfterFirstSwing,
            $"thinkAttack must keep swinging after the flag drops; HP stayed at {victim.CurHp}");
    }
}