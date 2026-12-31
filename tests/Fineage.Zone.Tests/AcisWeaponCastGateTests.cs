using System.Text.Json;
using Fineage.Game;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis cast gates: no spurious weaponsAllowed on Frenzy/Angelic Icon/Zealot; mastery + charge paths.</summary>
[Trait("Category", "Integration")]
public sealed class AcisWeaponCastGateTests
{
    const int LongSword = 2;
    const int Club = 4;
    const int GreatSword = 78;
    const int WillowStaffBigBlunt = 8;
    const int ShortBow = 13;
    const int ShortSpear = 15;
    const int SpikedGloves = 253;
    const int KatanaDual = 2523;

    const int Frenzy = 176;
    const int AngelicIcon = 406;
    const int Zealot = 420;
    const int SwordBluntMastery = 217;
    const int SonicFocus = 8;
    const int FocusedForce = 50;

    static void ResolveCast(NetTestKit kit, ZoneEntity player)
    {
        kit.Now = kit.Now.AddSeconds(10);
        kit.World.ResolvePendingHitNow(player);
    }

    static int SysMsgCount(NetBridgeRecorder rec, int id) =>
        rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)).Count(m => ((SystemMessageMsg)m[1]!).Id == id);

    [Theory]
    [InlineData(Frenzy, 46)]     // Destroyer
    [InlineData(AngelicIcon, 5)] // Paladin
    [InlineData(Zealot, 48)]     // Tyrant
    public async Task Pinch_skills_cast_with_2h_sword_and_2h_blunt_at_low_hp(int skillId, int classId)
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: classId, race: 3, level: 80);
        player.KnownSkills[skillId] = 3;
        player.MaxMp = player.CurMp = 5000;
        player.MaxHp = 4000;
        player.CurHp = 1000; // 25% — satisfies aCis <player hp="30"/> on 176 / 406 / 420
        foreach (int weapon in new[] { GreatSword, WillowStaffBigBlunt })
        {
            player.Inventory!.Equip(player.Inventory.Add(weapon));
            Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, player.ObjectId, CancellationToken.None));
            player.Abnormals.Clear();
        }
    }

    [Theory]
    [InlineData(AngelicIcon, 5, ShortBow)]
    [InlineData(AngelicIcon, 5, ShortSpear)]
    [InlineData(Zealot, 48, ShortBow)]
    public async Task Pinch_skills_have_no_acis_weaponAllowed_gate_wrong_weapon_still_casts(
        int skillId, int classId, int wrongWeapon)
    {
        // aCis 406/420: only <player hp="30"/> in <cond>; weapon splits are inside buff funcs, not cast refusal.
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: classId, race: 3, level: 80);
        player.KnownSkills[skillId] = 1;
        player.MaxMp = player.CurMp = 5000;
        player.MaxHp = 4000;
        player.CurHp = 1000;
        player.Inventory!.Equip(player.Inventory.Add(wrongWeapon));
        Assert.Null(await kit.World.TrySkillUseAsync(session, skillId, player.ObjectId, CancellationToken.None));
    }

    [Theory]
    [InlineData(LongSword, "SWORD")]
    [InlineData(GreatSword, "BIGSWORD")]
    public void Sword_blunt_mastery_adds_flat_pAtk_for_1h_and_2h_weapons(int weaponId, string _)
    {
        var game = GameData.LoadDefault();
        var bag = new PlayerInventory(game.Items);
        var player = new ZoneEntity
        {
            ObjectId = 1,
            Kind = ZoneEntityKind.Player,
            ClassId = 45,
            Level = 40,
            Inventory = bag,
        };
        bag.Equip(bag.Add(weaponId));
        var world = TestZoneWorld.Own(new ZoneWorld(
            loadTestCombat: LoadTestCombatSettings.Disabled,
            expertisePenalty: true,
            trainerSpLearn: true,
            adminPolicy: ZoneTestAdminPolicy.DefaultWorldGate));
        world.PlaceEntity(player);
        ZoneWorld.InvalidatePlayerStatModsCache(player);
        int baseline = world.PlayerStats(player).PAtk;
        player.KnownSkills[SwordBluntMastery] = 10; // +14 flat pAtk at level 10 (skill-passives.json)
        ZoneWorld.InvalidatePlayerStatModsCache(player);
        int boosted = world.PlayerStats(player).PAtk;
        Assert.True(boosted > baseline, $"mastery should add pAtk with {weaponId} equipped (aCis BIGSWORD+SWORD kinds)");
    }

    [Fact]
    public async Task Sonic_focus_pending_hit_does_not_exceed_cap_if_charges_jump_during_cast()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 2, race: 0, level: 80);
        player.KnownSkills[SonicFocus] = 7;
        player.Inventory!.Equip(player.Inventory.Add(KatanaDual));
        player.ForceCharges = 6;
        Assert.Null(await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        player.ForceCharges = 7;
        ResolveCast(kit, player);
        Assert.Equal(7, player.ForceCharges);
    }

    [Fact]
    public async Task Fishing_skill_skips_catalog_cast_condition_on_SkillCastConditionsMet()
    {
        // Mobius 1312–1314: fishing path owns gates; SkillCastConditionsMet must not refuse here.
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 0, race: 0, level: 80);
        var fake = new SkillDefinition(FishingProtocol.PumpingSkillId, "Pumping", passive: false, operateType: "A1",
            targetType: "SELF", castRange: 0, reuseDelayMs: 0, abnormalTimeSeconds: 0, isDebuff: false,
            levels: [new SkillLevelData(1, mpConsume: 0, power: 0)])
        {
            CastConditionBlocks =
            [
                new SkillCastConditionBlock
                {
                    Condition = SkillCastCondition.Parse(
                        JsonDocument.Parse("""{"op":"player","hp":1}""").RootElement)!
                }
            ],
            UsingKinds = ["BOW"],
        };
        player.MaxHp = 4000;
        player.CurHp = 4000;
        Assert.True(kit.World.SkillCastConditionsMet(session, player, null, fake, FishingProtocol.PumpingSkillId,
            out int? refusal, out bool _));
        Assert.Null(refusal);
    }

    [Fact]
    public async Task Skill_refusal_sends_single_unsuitable_system_message()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 2, race: 0, level: 80);
        player.KnownSkills[SonicFocus] = 7;
        player.ForceCharges = 7;
        player.Inventory!.Equip(player.Inventory.Add(KatanaDual));
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, SonicFocus, player.ObjectId, CancellationToken.None));
        Assert.Equal(1, SysMsgCount(rec, ZoneWorld.SysMsgUnsuitableTerms));
    }

    [Fact]
    public async Task Focused_force_without_weapon_is_refused_with_skill_name_param()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (session, player) = await kit.EnterAsync(classId: 48, race: 3, level: 80);
        player.KnownSkills[FocusedForce] = 7;
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        Assert.Equal(SkillProtocol.UnsuitableTerms,
            await kit.World.TrySkillUseAsync(session, FocusedForce, player.ObjectId, CancellationToken.None));
        var msg = rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage))
            .Select(m => (SystemMessageMsg)m[1]!)
            .Single(m => m.Id == ZoneWorld.SysMsgUnsuitableTerms);
        Assert.Contains("Focused Force", msg.Text);
        Assert.Contains(msg.Params, p => p.Contains("Focused Force", StringComparison.Ordinal));
    }
}