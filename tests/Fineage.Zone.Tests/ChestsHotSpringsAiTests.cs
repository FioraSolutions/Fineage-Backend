using Fineage.Game.Services;
using Fineage.Zone.Combat;
using Fineage.Zone.Spawns;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>aCis <c>Chests</c> + <c>HotSpringDisease</c> (#1734 PR4).</summary>
public sealed class ChestsHotSpringsAiTests
{
    const int Px = NetTestKit.ElfX;
    const int Py = NetTestKit.ElfY;
    const int Pz = NetTestKit.ElfZ;
    const int ChestOid = 9_320_001;
    const int MobOid = 9_320_002;
    const int DeluxeKey = 2229;
    const int Unlock = 27;
    const int BoxNpc = 18265;

    sealed class AlwaysBoxRoll : Random
    {
        public override int Next(int maxValue) => 0;
        public override int Next(int minValue, int maxValue) => minValue;
        public override double NextDouble() => 0d;
    }

    sealed class AlwaysMimicRoll : Random
    {
        public override int Next(int maxValue) => maxValue > 0 ? maxValue - 1 : 0;
        public override int Next(int minValue, int maxValue) => maxValue > minValue ? maxValue - 1 : minValue;
        public override double NextDouble() => 0.99d;
    }

    static SpawnNpcDefinition Chest(int objectId, int npcId = BoxNpc) =>
        new(objectId, npcId, "Chest", Px + 40, Py, Pz, 0, true, 1_000, 1f, 80f, 0, 0, "", "Chest",
            Level: 21, AttackRange: 40, AttackSpeed: 253, Aggressive: false, AggroRange: 0, Lethalable: true);

    static SpawnNpcDefinition HotSpringsMob(int objectId, int npcId) =>
        new(objectId, npcId, "HotMob", Px + 40, Py, Pz, 0, true, 20_000, 200f, 80f, 0, 0, "",
            Level: 76, Aggressive: true, AggroRange: 300);

    [Fact]
    public void Catalog_matches_sonizs123_Chests_npc_list()
    {
        var catalog = AttackableAiScriptCatalog.LoadDefault();
        foreach (int id in new[] { 18265, 18298, 21801, 21822 })
            Assert.True(catalog.Chest(id));
    }

    [Fact]
    public async Task Deluxe_key_on_revealed_box_kills_with_special_drop()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["chest4"] = new("chest4", true, [Chest(ChestOid)])
            }), "chest4", combatRandom: new AlwaysBoxRoll());
        var (_, player) = await kit.EnterAsync(level: 40);
        Assert.True(kit.World.TryGetEntityById(ChestOid, out var chest));

        kit.World.ApplyOpenChestOnStep(player!, chest!, DeluxeKey, 2, forceSuccess: true);

        Assert.True(chest!.ChestSpecialDrop);
        Assert.True(chest.CurHp <= 0);
        Assert.True(chest.ChestRevealedAsBox);
    }

    [Fact]
    public async Task Unlock_on_revealed_box_self_destructs_not_special_drop()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["chest4"] = new("chest4", true, [Chest(ChestOid)])
            }), "chest4", combatRandom: new AlwaysBoxRoll());
        var (_, player) = await kit.EnterAsync(level: 40);
        Assert.True(kit.World.TryGetEntityById(ChestOid, out var chest));

        kit.World.ApplyOpenChestOnStep(player!, chest!, Unlock, 1);

        Assert.False(chest!.ChestSpecialDrop);
        Assert.True(chest.CurHp <= 0);
    }

    [Fact]
    public async Task Failed_deluxe_key_despawns_with_no_loot()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["chest4"] = new("chest4", true, [Chest(ChestOid)])
            }), "chest4", combatRandom: new AlwaysBoxRoll());
        var (_, player) = await kit.EnterAsync(level: 40);
        Assert.True(kit.World.TryGetEntityById(ChestOid, out var chest));

        kit.World.ApplyOpenChestOnStep(player!, chest!, DeluxeKey, 1, forceSuccess: false);

        Assert.False(kit.World.TryGetEntityById(ChestOid, out _));
        Assert.Equal(0, kit.World.GroundItemCount());
    }

    [Fact]
    public async Task Mimic_roll_on_unlock_aggroes_without_killing()
    {
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["chest4"] = new("chest4", true, [Chest(ChestOid)])
            }), "chest4", combatRandom: new AlwaysMimicRoll());
        var (_, player) = await kit.EnterAsync(level: 40);
        Assert.True(kit.World.TryGetEntityById(ChestOid, out var chest));
        chest!.MaxHp = chest.CurHp = 5_000;

        kit.World.ApplyOpenChestOnStep(player!, chest, Unlock, 1);

        Assert.True(chest.CurHp > 0);
        Assert.False(chest.ChestRevealedAsBox);
        Assert.Equal(player!.ObjectId, chest.AggroTargetId);
    }

    [Fact]
    public async Task Hot_springs_mob_applies_disease_level_one_then_escalates()
    {
        const int mobId = 21314;
        var alwaysProc = new AlwaysBoxRoll();
        var kit = new NetTestKit(LoadTestCombatSettings.Disabled,
            SpawnCatalog.From(new Dictionary<string, SpawnMapDefinition>
            {
                ["hs4"] = new("hs4", true, [HotSpringsMob(MobOid, mobId)])
            }), "hs4", combatRandom: alwaysProc);
        var (_, player) = await kit.EnterAsync(level: 76);
        Assert.True(kit.World.TryGetEntityById(MobOid, out var mob));

        long now = kit.Now.ToUnixTimeMilliseconds();
        kit.World.NpcMeleeSwingOnStep(mob!, player!, now);
        var catalog = AttackableAiScriptCatalog.LoadDefault();
        Assert.Contains(player!.Abnormals, a => a.Id == catalog.HotSpringsMalariaSkillId && a.SkillLevel == 1);
        Assert.Contains(player.Abnormals, a => a.Id == 4551 && a.SkillLevel == 1);

        player.Abnormals.RemoveAll(_ => true);
        player.Abnormals.Add(new ZoneAbnormalEntry
        {
            Id = 4551,
            SkillLevel = 3,
            Value = 1,
            Slot = "TEST",
            ExpiresAtUnixMs = now + 60_000
        });

        kit.AdvanceToTickCovering(now + 5_000);
        kit.World.NpcMeleeSwingOnStep(mob!, player, now + 5_000);
        Assert.Contains(player.Abnormals, a => a.Id == 4551 && a.SkillLevel == 4);
    }
}