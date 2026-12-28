using System.Buffers.Binary;
using Fineage.Game;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone;
using Fineage.Zone.Combat;
using Fineage.Zone.Net;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>BE-8 PR B (#1426): extended polearm splash rows on Attack when <see cref="ZoneCombatSettings.EnableExtendedAttackSplash"/> is on.</summary>
[Collection(nameof(AttackExtendedSplashCollection))]
public sealed class AttackExtendedSplashTests
{
    const int Warlord = 3;
    const int GreatSpear = 16;
    const int MobFront = 9_403_001;
    const int MobSide = 9_403_002;
    const int MobBehind = 9_403_003;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    sealed class ExtendedSplashSettingScope : IDisposable
    {
        public ExtendedSplashSettingScope(bool enabled) =>
            ZoneCombatSettings.SetEnableExtendedAttackSplashForTests(enabled);

        public void Dispose()
        {
            ZoneCombatSettings.ResetEnableExtendedAttackSplashForTests();
            AttackSplashWireSnapshot.ResetTruncationWarnForTests();
        }
    }

    static IDisposable ExtendedOn() => new ExtendedSplashSettingScope(true);

    static IDisposable ExtendedOff() => new ExtendedSplashSettingScope(false);

    static NetTestKit PoleKit(Random? combatRandom = null)
    {
        int px = NetTestKit.ElfX;
        int py = NetTestKit.ElfY;
        int pz = NetTestKit.ElfZ;
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobFront, 90000 + 3001, "Front", px + 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobSide, 90000 + 3002, "Side", px + 50, py + 40, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobBehind, 90000 + 3003, "Behind", px - 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["splash"] = new("splash", true, npcs) }),
            "splash",
            geo: Fineage.Zone.Geo.GeoEngine.Empty,
            combatRandom: combatRandom ?? new AlwaysRoll());
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player, NetBridgeRecorder Rec)> EnterAsync(
        NetTestKit kit)
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.CurMp = player.MaxMp = 5000;
        player.Inventory!.Equip(player.Inventory.Add(GreatSpear));
        kit.World.RefreshGearSkills(player);
        foreach (int id in new[] { MobFront, MobSide, MobBehind })
        {
            if (kit.World.TryGetEntityById(id, out var mob))
            {
                mob!.MaxHp = mob.CurHp = 80_000;
            }
        }

        return (kit, session, player, rec);
    }

    static byte[] EncodeSwing(AttackMsg attack) =>
        NetCodec.EncodeAttackState(new AttackStateMsg
        {
            AttackerValue = (ulong)(uint)attack.AttackerObjectId,
            AttackerGeneration = attack.AttackerWireGeneration,
            TargetValue = (ulong)(uint)attack.TargetObjectId,
            TargetGeneration = attack.TargetWireGeneration,
            Damage = attack.Damage,
            Flags = attack.Flags,
            AttackerX = attack.AttackerX,
            AttackerY = attack.AttackerY,
            AttackerZ = attack.AttackerZ,
            TargetX = attack.TargetX,
            TargetY = attack.TargetY,
            TargetZ = attack.TargetZ,
            ExtraHits = AttackFanoutEncoding.BuildExtraHits(attack)
        });

    static async Task<AttackMsg> SwingOnceAsync(NetTestKit kit, ZoneSession session, NetBridgeRecorder rec, int targetId)
    {
        rec.Calls.Clear();
        Assert.Null(await kit.World.TryAttackAsync(session, targetId, CancellationToken.None));
        var swings = rec.Of(nameof(IWorldEventPublisher.FanoutAttackState))
            .Select(a => (AttackMsg)a[1]!)
            .ToList();
        return Assert.Single(swings);
    }

    static async Task ResolveSwingAsync(NetTestKit kit, ZoneEntity player)
    {
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
        kit.World.ResolvePendingHitNow(player);
    }

    [Fact]
    public async Task Setting_off_pole_swing_matches_legacy_53_byte_frame()
    {
        using var _ = ExtendedOff();
        var kit = PoleKit();
        var (_, session, player, rec) = await EnterAsync(kit);
        session.SelectedTargetId = MobFront;
        var swing = await SwingOnceAsync(kit, session, rec, MobFront);
        byte[] bytes = EncodeSwing(swing);
        Assert.Equal(53, bytes.Length);
        Assert.Null(swing.SplashHits);
    }

    [Fact]
    public async Task Setting_on_includes_side_splash_row_with_hit_flags()
    {
        using var _ = ExtendedOn();
        var kit = PoleKit();
        var (_, session, player, rec) = await EnterAsync(kit);
        session.SelectedTargetId = MobFront;
        int sideHp = kit.World.TryGetEntityById(MobSide, out var side) ? side!.CurHp : 0;
        var swing = await SwingOnceAsync(kit, session, rec, MobFront);
        Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutAttackState)));

        Assert.NotNull(swing.SplashHits);
        var row = Assert.Single(swing.SplashHits!);
        Assert.Equal(MobSide, row.TargetObjectId);
        Assert.True(row.Damage > 0);
        Assert.True(row.Damage > 0 || (row.Flags & ZoneCombat.HitFlagMiss) != 0);

        byte[] bytes = EncodeSwing(swing);
        Assert.True(bytes.Length > 53);
        var decoded = NetCodec.DecodeAttackState(bytes);
        var wire = Assert.Single(decoded.ExtraHits);
        Assert.Equal(row.TargetObjectId, wire.TargetObjectId);
        Assert.Equal(row.Damage, wire.Damage);
        Assert.Equal(row.Flags, wire.Flags);

        await ResolveSwingAsync(kit, player);
        Assert.True(side!.CurHp < sideHp);
    }

    [Fact]
    public void Missed_splash_rows_are_still_present_on_the_wire_snapshot()
    {
        using var _ = ExtendedOn();
        var splash = new List<PendingMeleeHit>
        {
            new(1, MobSide, 0, 0, ZoneCombat.HitFlagMiss)
        };
        var rows = AttackSplashWireSnapshot.FromPendingHits(splash, MobFront);
        var row = Assert.Single(rows!);
        Assert.Equal(MobSide, row.TargetObjectId);
        Assert.Equal(0, row.Damage);
        Assert.Equal(ZoneCombat.HitFlagMiss, row.Flags);
    }

    [Fact]
    public async Task Focus_attack_with_extended_on_emits_no_extra_tail()
    {
        using var _ = ExtendedOn();
        var kit = PoleKit();
        var (_, session, player, rec) = await EnterAsync(kit);
        const int focusAttack = 317;
        var focus = kit.Game.Skills.Find(focusAttack)!;
        Assert.True(focus.TryLevelData(1, out var focusLv));
        Assert.True(kit.World.ApplyAbnormalFromSkill(focus, focusLv, player, force: true));
        session.SelectedTargetId = MobFront;
        var swing = await SwingOnceAsync(kit, session, rec, MobFront);
        Assert.Null(swing.SplashHits);
        Assert.Equal(53, EncodeSwing(swing).Length);
    }

    [Fact]
    public async Task Behind_target_is_not_in_splash_tail()
    {
        using var _ = ExtendedOn();
        var kit = PoleKit();
        var (_, session, player, rec) = await EnterAsync(kit);
        session.SelectedTargetId = MobFront;
        int behindHp = kit.World.TryGetEntityById(MobBehind, out var behind) ? behind!.CurHp : 0;
        var swing = await SwingOnceAsync(kit, session, rec, MobFront);
        Assert.NotNull(swing.SplashHits);
        Assert.DoesNotContain(swing.SplashHits!, r => r.TargetObjectId == MobBehind);
        await ResolveSwingAsync(kit, player);
        Assert.Equal(behindHp, behind!.CurHp);
    }

    [Fact]
    public async Task Packet_damage_matches_hp_lost_for_primary_and_splash()
    {
        using var _ = ExtendedOn();
        var kit = PoleKit();
        var (_, session, player, rec) = await EnterAsync(kit);
        session.SelectedTargetId = MobFront;
        kit.World.TryGetEntityById(MobFront, out var front);
        kit.World.TryGetEntityById(MobSide, out var side);
        int frontHp = front!.CurHp;
        int sideHp = side!.CurHp;
        var swing = await SwingOnceAsync(kit, session, rec, MobFront);
        int packetFront = swing.Damage;
        int packetSide = swing.SplashHits![0].Damage;
        await ResolveSwingAsync(kit, player);
        Assert.Equal(frontHp - packetFront, front.CurHp);
        Assert.Equal(sideHp - packetSide, side.CurHp);
    }

    [Fact]
    public async Task Soulshot_on_every_hitting_row_spends_one_charge()
    {
        using var _ = ExtendedOn();
        var kit = PoleKit();
        var (_, session, player, rec) = await EnterAsync(kit);
        player.SoulshotCharged = true;
        session.SelectedTargetId = MobFront;
        var swing = await SwingOnceAsync(kit, session, rec, MobFront);
        Assert.NotEqual(0, swing.Flags & ZoneCombat.HitFlagSoulshot);
        Assert.NotEqual(0, swing.SplashHits![0].Flags & ZoneCombat.HitFlagSoulshot);
        Assert.False(player.SoulshotCharged);
    }

    [Fact]
    public void Extended_tail_emits_second_hit_and_splash_rows_together()
    {
        using var _ = ExtendedOn();
        const int primaryId = 100;
        const int splashId = 200;
        var swing = new AttackMsg
        {
            AttackerObjectId = 1,
            TargetObjectId = primaryId,
            Damage = 11,
            Flags = 1,
            SecondHit = (5, 0x20),
            SplashHits = [new AttackSplashHit(splashId, 7, ZoneCombat.HitFlagSoulshot)]
        };
        byte[] bytes = EncodeSwing(swing);
        Assert.Equal(-2, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(53, 4)));
        var decoded = NetCodec.DecodeAttackState(bytes);
        Assert.Equal(2, decoded.ExtraHits.Length);
        Assert.Equal(primaryId, decoded.ExtraHits[0].TargetObjectId);
        Assert.Equal(5, decoded.ExtraHits[0].Damage);
        Assert.Equal(0x20, decoded.ExtraHits[0].Flags);
        Assert.Equal(splashId, decoded.ExtraHits[1].TargetObjectId);
        Assert.Equal(7, decoded.ExtraHits[1].Damage);
        Assert.Equal(ZoneCombat.HitFlagSoulshot, decoded.ExtraHits[1].Flags);
    }

    [Fact]
    public void Dual_weapon_stays_on_legacy_positive_tail_when_extended_enabled()
    {
        using var _ = ExtendedOn();
        var swing = new AttackMsg
        {
            AttackerObjectId = 1,
            TargetObjectId = 2,
            Damage = 10,
            Flags = 0,
            SecondHit = (5, 0x20)
        };
        byte[] bytes = EncodeSwing(swing);
        Assert.Equal(53 + 4 + 5, bytes.Length);
        Assert.Equal(1, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(53, 4)));
        Assert.Equal(0, NetCodec.DecodeAttackState(bytes).ExtraHits[0].TargetObjectId);
    }

    [Fact]
    public void Fanout_move_barrier_collects_splash_target_ids()
    {
        var attack = new AttackMsg
        {
            AttackerObjectId = 1,
            TargetObjectId = 2,
            SplashHits = [new AttackSplashHit(99, 5, 0), new AttackSplashHit(0, 1, 0)]
        };
        var ids = new List<int>();
        FanoutCombatMoveBarriers.CollectObjectIds(FanoutKind.AttackState, new FanoutArgs(Payload: attack), ids);
        Assert.Equal([1, 2, 99], ids.OrderBy(x => x).ToArray());
    }

    [Theory]
    [InlineData(7, 7)]
    [InlineData(8, 8)]
    [InlineData(9, 8)]
    [InlineData(11, 8)]
    public void Wire_snapshot_respects_eight_row_cap(int splashVictimCount, int expectedWireRows)
    {
        using var _ = ExtendedOn();
        var splash = new List<PendingMeleeHit>();
        for (int i = 0; i < splashVictimCount; i++)
            splash.Add(new PendingMeleeHit(1, 100 + i, 10, 0, 0));
        var rows = AttackSplashWireSnapshot.FromPendingHits(splash, primaryTargetId: 9);
        Assert.NotNull(rows);
        Assert.Equal(expectedWireRows, rows!.Length);
        Assert.All(rows, r => Assert.NotEqual(9, r.TargetObjectId));
    }

    [Fact]
    public async Task Real_swing_truncates_wire_to_eight_rows_but_damages_every_splash_target()
    {
        using var _ = ExtendedOn();
        var kit = PoleKit();
        var (_, session, player, rec) = await EnterAsync(kit);
        player.TestCombatFuncs = [new SkillStatFunc(CombatStat.AtkCountMax, '=', [10])];
        int splashCap = kit.World.PlayerStats(player).AtkCountMax - 1;
        Assert.True(splashCap >= 9, "need at least nine splash victims to exercise wire truncation");

        var splashIds = new List<int> { MobSide };
        int px = player.X;
        int py = player.Y;
        int pz = player.Z;
        for (int i = splashIds.Count; i < splashCap; i++)
        {
            var extra = kit.World.SpawnMonsterAt(20001, px + 50, py + 12 + i * 5, pz);
            extra.MaxHp = extra.CurHp = 80_000;
            kit.World.EnterAoi(extra.ObjectId, extra.X, extra.Y);
            splashIds.Add(extra.ObjectId);
        }

        kit.World.EnterAoi(MobFront, px + 50, py);
        kit.World.EnterAoi(MobSide, px + 50, py + 40);

        var hps = splashIds.ToDictionary(
            id => id,
            id => kit.World.TryGetEntityById(id, out var entity) ? entity!.CurHp : 0);
        kit.World.TryGetEntityById(MobFront, out var front);
        int frontHp = front!.CurHp;

        session.SelectedTargetId = MobFront;
        var swing = await SwingOnceAsync(kit, session, rec, MobFront);

        Assert.NotNull(swing.SplashHits);
        Assert.Equal(8, swing.SplashHits!.Length);
        byte[] bytes = EncodeSwing(swing);
        Assert.Equal(-8, BinaryPrimitives.ReadInt32LittleEndian(bytes.AsSpan(53, 4)));
        Assert.Equal(8, NetCodec.DecodeAttackState(bytes).ExtraHits.Length);

        await ResolveSwingAsync(kit, player);

        Assert.True(front.CurHp < frontHp);
        foreach (int id in splashIds)
        {
            Assert.True(kit.World.TryGetEntityById(id, out var mob));
            Assert.True(mob!.CurHp < hps[id], $"splash target {id} should take damage");
        }
    }
}