using Fineage.Game;
using Fineage.Game.Services;
using Fineage.Game.Skills;
using Fineage.Net.Contract;
using Fineage.Protocol;
using Fineage.Zone.Net;
using Fineage.Zone.World;
using Fineage.Zone.Combat;
using Xunit;

namespace Fineage.Zone.Tests;

[Trait("Category", "Integration")]
public sealed class AcisCastConditionPrBZoneTests
{
    const int CompressedSoulshots = 5134;
    const int SymbolOfDefense = 454;
    const int VolcanoSignet = 1419;
    const int BattleForce = 5104;
    const int SpellForce = 5105;

    static NetBridgeRecorder Recorder(NetTestKit kit)
    {
        var (bridge, rec) = NetBridgeRecorder.Create();
        kit.World.NetBridge = bridge;
        return rec;
    }

    [Fact]
    public async Task Compressed_package_not_consumed_when_inventory_slots_full()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var rec = Recorder(kit);
        var (s, p) = await kit.EnterAsync(classId: 18);
        int package = p.Inventory!.Add(CompressedSoulshots).ObjectId;
        const int slotFiller = 7561;
        int limit = WarehouseRules.InventorySlots(p.Race);
        int targetUsed = limit - 9;
        var fillers = kit.Game.Items.Templates
            .Where(t => t.Kind == Fineage.Game.ItemKind.Etc && !t.Stackable)
            .Select(t => t.Id)
            .Where(id => id != CompressedSoulshots && p.Inventory!.CountOf(id) == 0)
            .GetEnumerator();
        while (p.Inventory!.Items.Count < targetUsed)
        {
            if (!fillers.MoveNext())
                break;
            p.Inventory.Add(fillers.Current, 1);
        }

        Assert.True(p.Inventory.Items.Count >= targetUsed,
            $"need {targetUsed} bag rows for invsize=10 gate, have {p.Inventory.Items.Count}/{limit}");

        Assert.Equal(InventoryProtocol.ConditionRestricted,
            await kit.World.TryUseItemAsync(s, package, CancellationToken.None));
        Assert.Equal(1, p.Inventory.CountOf(CompressedSoulshots));
        var msg = Assert.IsType<SystemMessageMsg>(
            Assert.Single(rec.Of(nameof(IWorldEventPublisher.FanoutSystemMessage)))[1]);
        Assert.Equal(SkillCastConditionRefusal.InventoryFull, msg.Id);
    }

    [Fact]
    public async Task Battle_force_and_spell_force_gate_signets()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (s, p) = await kit.EnterAsync(classId: 18, level: 80);
        long now = kit.Now.ToUnixTimeMilliseconds();
        p.KnownSkills[SymbolOfDefense] = 1;
        p.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = BattleForce,
            Value = 2,
            SkillLevel = 2,
            Slot = "PHYSICAL_STANCE",
            ExpiresAtUnixMs = now + 60_000
        });
        var battleSkill = GameData.LoadDefault().Skills.Require(SymbolOfDefense);
        Assert.True(kit.World.SkillCastConditionsMet(s, p, p, battleSkill, SymbolOfDefense, out _, out _));

        p.KnownSkills[VolcanoSignet] = 1;
        p.Abnormals.Clear();
        p.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = SpellForce,
            Value = 3,
            SkillLevel = 3,
            Slot = "MAGIC_STANCE",
            ExpiresAtUnixMs = now + 60_000
        });
        var volcano = GameData.LoadDefault().Skills.Require(VolcanoSignet);
        Assert.True(kit.World.SkillCastConditionsMet(s, p, p, volcano, VolcanoSignet, out _, out _));
    }

    [Fact]
    public async Task Element_seed_various_requires_two_distinct_elements()
    {
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (s, p) = await kit.EnterAsync(classId: 18, level: 80);
        const int AuraFlash = 1288;
        var skill = GameData.LoadDefault().Skills.Require(AuraFlash);
        long now = kit.Now.ToUnixTimeMilliseconds();
        p.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = 1285,
            Value = 1,
            SkillLevel = 1,
            Slot = "",
            ExpiresAtUnixMs = now + 60_000
        });
        bool fail = !kit.World.SkillCastConditionsMet(s, p, p, skill, AuraFlash, out _, out _);
        Assert.True(fail);
        p.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = 1286,
            Value = 1,
            SkillLevel = 1,
            Slot = "",
            ExpiresAtUnixMs = now + 60_000
        });
        Assert.True(kit.World.SkillCastConditionsMet(s, p, p, skill, AuraFlash, out _, out _));
    }
}