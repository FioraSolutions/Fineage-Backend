using Fineage.Game.Skills;
using Fineage.Zone.Combat;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis Tier 1: SLEEP wake on damage and HoT/MHoT ticking (pinned ref/acis-382-stable).</summary>
public sealed class AcisSleepHotParityTests
{
    const int Sleep = 1069;
    const int LesserHealingPotion = 1060;
    const int ManaPotion = 728;

    [Fact]
    public async Task Non_dot_hp_loss_wakes_sleep_and_fans_out_abnormal_clear()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 18);
        var template = kit.Game.Skills.Require(Sleep);
        template.TryLevelData(1, out var level);

        lock (kit.World)
        {
            Assert.True(kit.World.ApplyAbnormalFromSkill(template, level, player, force: true));
            Assert.Contains(player.Abnormals, a => a.Id == Sleep);
        }

        lock (kit.World)
            kit.World.ApplyTargetDamageOnStep(player, attacker: null, damage: 1);

        Assert.DoesNotContain(player.Abnormals, a => a.Id == Sleep);
        Assert.False(ZoneWorld.IsImmobilized(player));
    }

    [Fact]
    public async Task Sleep_end_paths_clear_cc_immobilize_like_natural_expiry()
    {
        var clock = new MutableClock { NowMs = 1_800_000_000_000L };
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(clock.NowMs));
        var (_, player) = await kit.EnterAsync(classId: 18);
        var template = kit.Game.Skills.Require(Sleep);
        template.TryLevelData(1, out var level);

        // Damage wakeup
        lock (kit.World)
        {
            Assert.True(kit.World.ApplyAbnormalFromSkill(template, level, player, force: true));
            Assert.True(ZoneWorld.IsImmobilized(player));
            kit.World.ApplyTargetDamageOnStep(player, attacker: null, damage: 1);
        }

        Assert.False(ZoneWorld.IsImmobilized(player));

        // Natural expiry (+ abnormal tick fan-out)
        lock (kit.World)
        {
            Assert.True(kit.World.ApplyAbnormalFromSkill(template, level, player, force: true));
            Assert.True(ZoneWorld.IsImmobilized(player));
            Assert.Single(player.Abnormals, a => a.Id == Sleep).ExpiresAtUnixMs = clock.NowMs;
        }

        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
        Assert.False(ZoneWorld.IsImmobilized(player));

        // Slot dispel (same movement gate as expiry — slot cleared, no extra halt hook).
        lock (kit.World)
        {
            Assert.True(kit.World.ApplyAbnormalFromSkill(template, level, player, force: true));
            Assert.True(ZoneWorld.IsImmobilized(player));
            Assert.Equal(1, ZoneAbnormals.DispelBySlot(player.Abnormals, "SLEEP", 99));
        }

        Assert.False(ZoneWorld.IsImmobilized(player));
    }

    [Fact]
    public async Task Dot_hp_loss_does_not_wake_sleep()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (_, player) = await kit.EnterAsync(classId: 18);
        var template = kit.Game.Skills.Require(Sleep);
        template.TryLevelData(1, out var level);

        lock (kit.World)
        {
            Assert.True(kit.World.ApplyAbnormalFromSkill(template, level, player, force: true));
            kit.World.ApplyTargetDamageOnStep(player, attacker: null, damage: 1, awake: false, isDot: true);
        }

        Assert.Contains(player.Abnormals, a => a.Id == Sleep);
    }

    [Fact]
    public async Task Lesser_healing_potion_ticks_7x16_hp_every_2s_per_acis_2031()
    {
        var hots = SkillHotCatalog.LoadDefault();
        Assert.True(hots.TryGet(2031, out var hot));
        Assert.Equal(7, hot.TickCountAt(1));
        Assert.Equal(16, SkillHotCatalog.HpGainFromTick(hot.HpAt(1)));
        Assert.Equal(2000, hot.PeriodMs);

        var clock = new MutableClock { NowMs = 1_800_000_000_000L };
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(clock.NowMs));
        var (s, p) = await kit.EnterAsync(classId: 18);
        int potion = Grant(kit, p, LesserHealingPotion);
        p.CurHp = 1;

        Assert.Null(await kit.World.TryUseItemAsync(s, potion, CancellationToken.None));
        Assert.Equal(1, p.CurHp);
        var hotAb = Assert.Single(p.Abnormals, a => a.Id == 2031);
        Assert.Equal(7, hotAb.HotTicksRemaining);

        await AdvanceHotTicksAsync(kit, clock, 2);
        Assert.Equal(17, p.CurHp);

        for (int i = 1; i < 7; i++)
        {
            await AdvanceHotTicksAsync(kit, clock, 2);
            Assert.Equal(1 + 16 * (i + 1), p.CurHp);
        }

        Assert.DoesNotContain(p.Abnormals, a => a.Id == 2031 && a.HotTicksRemaining > 0);
        Assert.Equal(1 + 16 * 7, p.CurHp);
    }

    [Fact]
    public async Task Lesser_healing_potion_late_abnormal_ticks_still_land_all_7_heals()
    {
        const int lateTickSlipMs = 250;
        var clock = new MutableClock { NowMs = 1_800_000_000_000L };
        var kit = new NetTestKit(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            clock: () => DateTimeOffset.FromUnixTimeMilliseconds(clock.NowMs));
        var (s, p) = await kit.EnterAsync(classId: 18);
        int potion = Grant(kit, p, LesserHealingPotion);
        p.CurHp = 1;

        Assert.Null(await kit.World.TryUseItemAsync(s, potion, CancellationToken.None));
        Assert.Equal(7, Assert.Single(p.Abnormals, a => a.Id == 2031).HotTicksRemaining);

        for (int tick = 0; tick < 7; tick++)
        {
            Interlocked.Add(ref clock.NowMs, 2000 + lateTickSlipMs);
            await kit.World.RunAbnormalTickAsync(CancellationToken.None);
            Assert.Equal(1 + 16 * (tick + 1), p.CurHp);
        }

        Assert.Equal(113, p.CurHp);
        Assert.DoesNotContain(p.Abnormals, a => a.Id == 2031 && a.HotTicksRemaining > 0);
    }

    [Fact]
    public async Task Mana_potion_728_stays_instant_mana_not_hot()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (s, p) = await kit.EnterAsync(classId: 18);
        int potion = Grant(kit, p, ManaPotion, 2);
        p.CurMp = 0;

        Assert.Null(await kit.World.TryUseItemAsync(s, potion, CancellationToken.None));
        Assert.Equal(Math.Min(p.MaxMp, 1000), p.CurMp);
        Assert.DoesNotContain(p.Abnormals, a => a.Id == 728);
    }

    static int Grant(NetTestKit kit, ZoneEntity player, int itemId, int count = 1)
    {
        lock (kit.World)
        {
            var item = player.Inventory!.Add(itemId, count);
            player.Inventory.DiscardChanges();
            return item.ObjectId;
        }
    }

    static async Task AdvanceHotTicksAsync(NetTestKit kit, MutableClock clock, int seconds)
    {
        Interlocked.Add(ref clock.NowMs, seconds * 1000);
        await kit.World.RunAbnormalTickAsync(CancellationToken.None);
    }

    sealed class MutableClock
    {
        internal long NowMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
    }
}