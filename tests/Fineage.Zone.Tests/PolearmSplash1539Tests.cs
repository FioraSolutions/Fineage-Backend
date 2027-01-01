using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.Geo;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>#1539: aCis-aligned polearm AtkCountMax fold and doAttackHitByPole splash.</summary>
public sealed class PolearmSplash1539Tests
{
    const int Warlord = 3;
    const int GreatSpear = 16;
    const int LanceAngerNo3599 = 4858;
    const int SquiresSword = 2369;
    const int FellSwoop = 421;
    const int FocusAttack = 317;
    const int MobPrimary = 9_539_001;
    const int MobExtra1 = 9_539_002;
    const int MobExtra2 = 9_539_003;
    const int MobOutOfArc = 9_539_004;
    const int MobTooFar = 9_539_005;
    const int PeaceNpc = 9_539_010;

    sealed class AlwaysRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    static NetTestKit Kit()
    {
        int px = NetTestKit.ElfX;
        int py = NetTestKit.ElfY;
        int pz = NetTestKit.ElfZ;
        var npcs = new List<SpawnNpcDefinition>
        {
            new(MobPrimary, 90000 + 5391, "Primary", px + 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobExtra1, 90000 + 5392, "Extra1", px + 50, py + 40, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobExtra2, 90000 + 5393, "Extra2", px + 50, py - 40, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobOutOfArc, 90000 + 5394, "Behind", px - 50, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(MobTooFar, 90000 + 5395, "Far", px + 600, py, pz, 0, true, 80_000, 1f, 1f, 60, 0, "", "Monster",
                Level: 20, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true),
            new(PeaceNpc, 90000 + 5396, "Trader", px + 40, py + 40, pz, 0, true, 50_000, 1f, 1f, 60, 0, "", "Folk",
                Level: 70, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true)
        };
        return new NetTestKit(
            LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition> { ["pole1539"] = new("pole1539", true, npcs) }),
            "pole1539",
            geo: GeoEngine.Empty,
            combatRandom: new AlwaysRoll());
    }

    static async Task<(NetTestKit Kit, ZoneSession Session, ZoneEntity Player)> EnterAsync(int weaponItemId = GreatSpear,
        int? masteryLevel = null)
    {
        var kit = Kit();
        var (session, player) = await kit.EnterAsync(classId: Warlord, race: 0, level: 60);
        player.Inventory!.Equip(player.Inventory.Add(weaponItemId));
        kit.World.RefreshGearSkills(player);
        if (masteryLevel is int ml)
            player.KnownSkills[216] = ml;
        foreach (int id in new[] { MobPrimary, MobExtra1, MobExtra2, MobOutOfArc, MobTooFar, PeaceNpc })
        {
            if (kit.World.TryGetEntityById(id, out var mob))
                mob!.MaxHp = mob.CurHp = 80_000;
        }
        return (kit, session, player);
    }

    static async Task SwingAsync(NetTestKit kit, ZoneSession session, int targetId = MobPrimary)
    {
        session.SelectedTargetId = targetId;
        Assert.Null(await kit.World.TryAttackAsync(session, targetId, CancellationToken.None));
        kit.Now = kit.Now.AddSeconds(2);
        await kit.World.RunCombatTickAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Mastery_216_lv1_adds_five_lv9_adds_ten_only_with_pole()
    {
        var (kitPole, _, pole) = await EnterAsync(LanceAngerNo3599, masteryLevel: 1);
        Assert.Equal(9, kitPole.World.PlayerAtkCountMax(pole));
        var (kitSword, _, sword) = await EnterAsync(SquiresSword, masteryLevel: 9);
        Assert.Equal(0, kitSword.World.PlayerAtkCountMax(sword));
        var (kitPole9, _, pole9) = await EnterAsync(LanceAngerNo3599, masteryLevel: 9);
        Assert.Equal(14, kitPole9.World.PlayerAtkCountMax(pole9));
    }

    [Fact]
    public async Task Equip_3599_then_unequip_changes_atk_count_max()
    {
        var (kit, _, player) = await EnterAsync(GreatSpear);
        Assert.Equal(4, kit.World.PlayerAtkCountMax(player));
        var pole = player.Inventory!.GetEquipped(PaperdollSlot.RHand);
        Assert.NotNull(pole);
        player.Inventory.Unequip(pole);
        kit.World.RefreshGearSkills(player);
        Assert.Equal(0, kit.World.PlayerAtkCountMax(player));
        player.Inventory.Equip(player.Inventory.Add(GreatSpear));
        kit.World.RefreshGearSkills(player);
        Assert.Equal(4, kit.World.PlayerAtkCountMax(player));
    }

    [Fact]
    public async Task Splash_hits_exact_cap_in_arc_and_range_not_behind_or_far()
    {
        var (kit, session, player) = await EnterAsync(GreatSpear, masteryLevel: 1);
        int extraCap = kit.World.PlayerAtkCountMax(player) - 1; // 0+4+5 => 8 extras
        Assert.Equal(8, extraCap);

        int hpE1 = kit.World.TryGetEntityById(MobExtra1, out var e1) ? e1!.CurHp : 0;
        int hpE2 = kit.World.TryGetEntityById(MobExtra2, out var e2) ? e2!.CurHp : 0;
        int hpBehind = kit.World.TryGetEntityById(MobOutOfArc, out var behind) ? behind!.CurHp : 0;
        int hpFar = kit.World.TryGetEntityById(MobTooFar, out var far) ? far!.CurHp : 0;
        int hpPeace = kit.World.TryGetEntityById(PeaceNpc, out var peace) ? peace!.CurHp : 0;

        await SwingAsync(kit, session);

        Assert.True(e1!.CurHp < hpE1);
        Assert.True(e2!.CurHp < hpE2);
        Assert.Equal(hpBehind, behind!.CurHp);
        Assert.Equal(hpFar, far!.CurHp);
        Assert.Equal(hpPeace, peace!.CurHp);
    }

    [Fact]
    public async Task One_soulshot_charge_per_swing_when_splash_lands()
    {
        var (kit, session, player) = await EnterAsync(GreatSpear);
        player.SoulshotCharged = true;
        await SwingAsync(kit, session);
        Assert.False(player.SoulshotCharged);
        player.SoulshotCharged = true;
        await SwingAsync(kit, session);
        Assert.False(player.SoulshotCharged);
    }

    [Fact]
    public async Task Focus_attack_with_all_atk_sources_sets_stat_one_and_blocks_splash()
    {
        var (kit, session, player) = await EnterAsync(GreatSpear, masteryLevel: 45);
        var fell = kit.Game.Skills.Find(FellSwoop);
        var focus = kit.Game.Skills.Find(FocusAttack);
        Assert.NotNull(fell);
        Assert.NotNull(focus);
        Assert.True(fell!.TryLevelData(5, out var fellLv));
        Assert.True(focus!.TryLevelData(1, out var focusLv));
        Assert.True(kit.World.ApplyAbnormalFromSkill(fell, fellLv, player, force: true));
        Assert.Equal(19, kit.World.PlayerAtkCountMax(player));
        Assert.True(kit.World.ApplyAbnormalFromSkill(focus, focusLv, player, force: true));
        Assert.Equal(1, kit.World.PlayerAtkCountMax(player));
        Assert.True(kit.World.HasPolearmSingleTarget(player));

        int mateHp = kit.World.TryGetEntityById(MobExtra1, out var mate) ? mate!.CurHp : 0;
        await SwingAsync(kit, session);
        Assert.Equal(mateHp, mate!.CurHp);
    }

    [Fact]
    public async Task Warlord_splashes_without_fell_swoop_when_mastery_and_3599_apply()
    {
        var (kit, session, _) = await EnterAsync(GreatSpear, masteryLevel: 9);
        int hp = kit.World.TryGetEntityById(MobExtra1, out var extra) ? extra!.CurHp : 0;
        await SwingAsync(kit, session);
        Assert.True(extra!.CurHp < hp);
    }
}