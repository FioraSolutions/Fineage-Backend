using Fineage.Accounts;
using Fineage.Game;
using Fineage.Protocol;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone;
using Fineage.Zone.World;
using Xunit;
using PeaceZone = Fineage.Zone.Geo.PeaceZone;

namespace Fineage.Zone.Tests;

/// <summary>BE-3 (#1426): attack validation during cast, preserved <c>Forced</c> on auto-attack, skill target fanout.</summary>
public sealed class CombatCastAttackSyncTests
{
    const int MobA = 9_400_101;
    const int MobB = 9_400_102;
    const int PvpMobId = 9_400_001;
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
        var skillKit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        var (skillSession, skillPlayer) = await skillKit.EnterAsync(classId: 0, race: 0, level: 5);
        var (whiteSession, _) = await skillKit.EnterAsync(classId: 0, race: 0);
        skillPlayer.Inventory!.Equip(skillPlayer.Inventory.Add(SquiresSword));
        skillPlayer.KnownSkills[PowerStrike] = 1;
        Assert.Null(await skillKit.World.TrySkillUseAsync(skillSession, PowerStrike, MobB, CancellationToken.None));
        Assert.Null(await skillKit.World.TrySelectTargetAsync(skillSession, whiteSession.ObjectId, CancellationToken.None));

        Assert.Null(await skillKit.World.TryAttackAsync(skillSession, whiteSession.ObjectId, CancellationToken.None, forced: false));
        Assert.False(skillPlayer.PvpFlagged);
        Assert.Equal(0, skillPlayer.Intent.AutoAttackTargetId);
        Assert.Equal(whiteSession.ObjectId, skillSession.SelectedTargetId);
    }

    [Fact]
    public async Task Plain_attack_on_own_servitor_is_refused_during_an_active_cast()
    {
        var clock = new MutableClock { Now = DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000) };
        var bench = new WorldBench(loadTestCombat: LoadTestCombatSettings.Disabled, clock: () => clock.Now, geo: GeoEngine.Empty);
        var owner = await bench.EnterAsync("tamer", "Tamer", [new StoredItem(57, 1000, -1)], x: X, y: Y, z: Z);
        owner.Player.KnownSkills[SummonKat] = 1;
        var kat = bench.World.SpawnServitor(owner.Player, SummonKat, 1)!;
        owner.Player.KnownSkills[PowerStrike] = 1;
        owner.Player.Inventory!.Equip(owner.Player.Inventory.Add(SquiresSword));
        Assert.Null(await bench.World.TrySelectTargetAsync(owner.Session, kat.ObjectId, CancellationToken.None));
        Assert.Null(await bench.World.TrySkillUseAsync(owner.Session, PowerStrike, kat.ObjectId, CancellationToken.None));

        int before = owner.Session.SelectedTargetId;
        Assert.Null(await bench.World.TryAttackAsync(owner.Session, kat.ObjectId, default, forced: false));
        Assert.Equal(0, owner.Player.Intent.AutoAttackTargetId);
        Assert.Equal(before, owner.Session.SelectedTargetId);
        Assert.DoesNotContain(
            bench.Rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)),
            a => ((AttackMsg)a[1]!).TargetObjectId == kat.ObjectId);
    }

    [Fact]
    public async Task Attack_on_already_selected_target_during_cast_is_refused_without_changing_selection()
    {
        var skillKit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        var (skillSession, skillPlayer) = await skillKit.EnterAsync(classId: 0, race: 0, level: 5);
        skillPlayer.Inventory!.Equip(skillPlayer.Inventory.Add(SquiresSword));
        skillPlayer.KnownSkills[PowerStrike] = 1;
        Assert.Null(await skillKit.World.TrySelectTargetAsync(skillSession, MobB, CancellationToken.None));

        long castStart = skillKit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await skillKit.World.TrySkillUseAsync(skillSession, PowerStrike, MobB, CancellationToken.None));
        Assert.True(skillKit.World.TryGetLivePlayer(skillSession, out var caster));
        Assert.True(caster.CastingUntilMs > castStart);
        Assert.Equal(MobB, skillSession.SelectedTargetId);

        Assert.Null(await skillKit.World.TryAttackAsync(skillSession, MobB, CancellationToken.None, forced: true));
        Assert.Equal(MobB, skillSession.SelectedTargetId);
        Assert.Equal(0, skillPlayer.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Manual_attack_during_cast_does_not_queue_auto_attack()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[PowerStrike] = 1;
        long castStart = kit.Now.ToUnixTimeMilliseconds();
        Assert.Null(await kit.World.TrySkillUseAsync(session, PowerStrike, MobB, CancellationToken.None));
        Assert.True(player.CastingUntilMs > castStart);

        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: false));
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.False(player.Intent.AutoAttackForced);
        Assert.False(player.Intent.PendingForceRevalidate);
    }

    [Fact]
    public async Task Attack_request_selects_unselected_target_during_cast_without_attack_or_approach()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[PowerStrike] = 1;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobB, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, PowerStrike, MobB, CancellationToken.None));
        Assert.True(player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds());
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));

        Assert.Equal(MobA, session.SelectedTargetId);
        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)),
            a => Equals(a[1], MobA));
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));
        Assert.True(player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds(), "Select must not abort the cast");
    }

    [Fact]
    public async Task Attack_request_on_already_selected_target_during_cast_is_refused_without_auto_attack()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        player.KnownSkills[PowerStrike] = 1;
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobB, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, PowerStrike, MobB, CancellationToken.None));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));

        Assert.Equal(MobA, session.SelectedTargetId);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));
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
    public async Task Running_auto_attack_does_not_swing_while_caster_is_mid_cast()
    {
        var (kit, session, attacker, _, victim, rec) = await NetPvpTests.SetupAsync();
        victim.PvpFlagged = true;
        attacker.Inventory!.Equip(attacker.Inventory.Add(SquiresSword));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, victim.ObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, victim.ObjectId, CancellationToken.None, forced: false));
        Assert.Equal(victim.ObjectId, attacker.Intent.AutoAttackTargetId);

        long castStart = kit.Now.ToUnixTimeMilliseconds();
        attacker.CastingUntilMs = castStart + 5_000;
        rec.Calls.Clear();

        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(attacker.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds());
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));
    }

    [Fact]
    public async Task Auto_attack_keeps_swinging_after_the_targets_pvp_flag_expires()
    {
        var (kit, session, attacker, _, victim, _) = await NetPvpTests.SetupAsync();
        victim.PvpFlagged = true;
        victim.MaxHp = victim.CurHp = 100_000;
        attacker.MaxHp = attacker.CurHp = 100_000;

        Assert.Null(await kit.World.TrySelectTargetAsync(session, victim.ObjectId, CancellationToken.None));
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

    [Fact]
    public async Task Pre_existing_auto_attack_waits_while_casting_then_resumes()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        Assert.Equal(MobA, player.Intent.AutoAttackTargetId);

        long castStart = kit.Now.ToUnixTimeMilliseconds();
        player.CastingUntilMs = castStart + 5_000;
        rec.Calls.Clear();

        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        Assert.True(player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds());
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutMoveState)));

        kit.Now = kit.Now.AddMilliseconds(5_500);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);
        kit.World.RunCombatTimersUntil(kit.Now.ToUnixTimeMilliseconds());

        Assert.Equal(MobA, player.Intent.AutoAttackTargetId);
        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)),
            a => ((AttackMsg)a[1]!).TargetObjectId == MobA);
    }

    [Fact]
    public async Task Running_auto_attack_aborts_when_target_dies_before_cast_ends()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        Assert.Equal(MobA, player.Intent.AutoAttackTargetId);

        player.CastingUntilMs = kit.Now.ToUnixTimeMilliseconds() + 5_000;

        Assert.True(kit.World.TryGetEntityById(MobA, out var mobA));
        mobA.CurHp = 0;
        mobA.Dead = true;

        long wait = player.CastingUntilMs - kit.Now.ToUnixTimeMilliseconds() + 500;
        kit.Now = kit.Now.AddMilliseconds(wait);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.False(player.Intent.AutoAttackForced);
    }

    [Fact]
    public async Task Running_auto_attack_aborts_after_cast_when_target_enters_peace_zone()
    {
        var (kit, session, attacker, other, victim, _) = await NetPvpTests.SetupAsync();
        victim.PvpFlagged = true;
        attacker.Inventory!.Equip(attacker.Inventory.Add(SquiresSword));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, victim.ObjectId, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, victim.ObjectId, CancellationToken.None, forced: true));
        Assert.Equal(victim.ObjectId, attacker.Intent.AutoAttackTargetId);

        attacker.CastingUntilMs = kit.Now.ToUnixTimeMilliseconds() + 5_000;

        kit.World.Peace = new PeaceZones([
            new PeaceZone
            {
                Name = "test_peace",
                MinZ = -10_000,
                MaxZ = 10_000,
                Nodes = [(-100, -100), (100, -100), (100, 100), (-100, 100)],
                MinX = -100,
                MaxX = 100,
                MinY = -100,
                MaxY = 100,
            }
        ]);
        victim.X = other.X = 10;
        victim.Y = other.Y = 10;

        long wait = attacker.CastingUntilMs - kit.Now.ToUnixTimeMilliseconds() + 500;
        kit.Now = kit.Now.AddMilliseconds(wait);
        await kit.World.RunPlayerCombatTickAsync(CancellationToken.None);

        Assert.Equal(0, attacker.Intent.AutoAttackTargetId);
        Assert.False(attacker.Intent.AutoAttackForced);
    }

    [Fact]
    public async Task Forced_resets_on_target_cancel_death_and_new_attack()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        Assert.True(player.Intent.AutoAttackForced);

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: true, CancellationToken.None));
        Assert.False(player.Intent.AutoAttackForced);

        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        Assert.True(player.Intent.AutoAttackForced);
        kit.World.ApplyPlayerDeathOnStep(player, killerObjectId: 0);
        Assert.False(player.Intent.AutoAttackForced);
    }

    [Fact]
    public async Task Forced_clears_on_load_test_teleport()
    {
        var teleportKit = new LoadTestCombatSettings(enabled: false, teleportEnabled: true, accountPrefix: "loadbot");
        var kit = new NetTestKit(loadTestCombat: teleportKit, TwoMobMap(), "be3");
        string account = "loadbot_tp";
        Assert.Equal(AddAccountStatus.Created, kit.Store.TryAddAccount(account, "hash", "salt", 1, null));
        Assert.Equal(CreateCharacterStatus.Ok, kit.Store.TryAddCharacter(account, "TpHero", classId: 0, race: 0, sex: 0, out var created,
            items: [], hasPosition: true, x: NetTestKit.ElfX, y: NetTestKit.ElfY, z: NetTestKit.ElfZ, level: 5));
        var (session, player) = await kit.EnterAsync(new NetTestKit.Character(account, created!.Id, created.Name, created.ClassId));
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        Assert.True(player.Intent.AutoAttackForced);

        Assert.Null(kit.World.TryLoadTestTeleport(session, player.X + 50, player.Y, player.Z));
        Assert.False(player.Intent.AutoAttackForced);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
    }

    [Fact]
    public async Task Re_attacking_the_same_target_skips_peer_broadcast_but_updates_self()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        var (peerSession, _) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        Assert.Contains(peerSession.ObjectId, player.Knownlist);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));

        var peerFrames = rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected))
            .Where(c => c.Length > 3 && (int)c[3]! == session.ObjectId)
            .ToList();
        Assert.Empty(peerFrames);
        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)),
            c => (c.Length <= 3 || (int)c[3]! == 0) && Equals(c[1], MobA));
        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)),
            a => ((AttackMsg)a[1]!).TargetObjectId == MobA);
    }

    /// <summary>
    /// Mobius CT0 <c>AttackRequest</c> (e4b90cdf): unselected target → <c>onAction</c> (select only); attack when already selected.
    /// </summary>
    [Fact]
    public async Task Attack_request_on_an_unselected_target_only_selects_mobius_parity()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        Assert.Equal(0, session.SelectedTargetId);

        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));

        Assert.Equal(MobA, session.SelectedTargetId);
        Assert.Equal(0, player.Intent.AutoAttackTargetId);
        Assert.False(player.Intent.AutoAttackForced);
        Assert.Contains(
            rec.Of(nameof(IWorldEventPublisher.FanoutTargetSelected)),
            c => Equals(c[1], MobA));
        Assert.Empty(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));

        rec.Calls.Clear();
        Assert.Null(await kit.World.TryAttackAsync(session, MobA, CancellationToken.None, forced: true));
        Assert.Equal(MobA, player.Intent.AutoAttackTargetId);
        Assert.True(player.Intent.AutoAttackForced);
    }

    [Fact]
    public async Task Unselect_target_cancel_clears_selection_without_peer_spam()
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled, TwoMobMap(), "be3");
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 5);
        player.KnownSkills[PowerStrike] = 1;
        player.Inventory!.Equip(player.Inventory.Add(SquiresSword));
        Assert.Null(await kit.World.TrySelectTargetAsync(session, MobA, CancellationToken.None));
        Assert.Null(await kit.World.TrySkillUseAsync(session, PowerStrike, MobA, CancellationToken.None));
        rec.Calls.Clear();

        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: true, CancellationToken.None));

        Assert.Equal(0, session.SelectedTargetId);
        Assert.Equal(MobA, (int)Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)))[1]!);
        int fanouts = rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)).Count;
        Assert.Null(await kit.World.TryCancelTargetAsync(session, unselect: true, CancellationToken.None));
        Assert.Equal(fanouts, rec.Of(nameof(IWorldEventPublisher.FanoutTargetUnselected)).Count);
        Assert.True(player.CastingUntilMs > kit.Now.ToUnixTimeMilliseconds(), "Unselect must not abort the cast");
    }
}