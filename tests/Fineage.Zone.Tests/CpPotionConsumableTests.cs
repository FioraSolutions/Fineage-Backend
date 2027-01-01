using System.Globalization;
using System.Xml.Linq;
using Fineage.Game.Services;
using Fineage.Protocol;
using Fineage.QaBots.Oracle;
using Fineage.Zone.World;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis C6 CP potions 5591 / 5592 → skill 2166 (COMBATPOINTHEAL). Expected heal and item reuse come from pinned
/// <c>ref/acis-382-stable</c>, not from zone code.
/// </summary>
public sealed class CpPotionConsumableTests
{
    const int CpPotion = 5591;
    const int GreaterCpPotion = 5592;
    const int SkillCpGaugePotion = 2166;

    static string RepoRoot =>
        Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    static int AcisCpHealPower(int skillLevel)
    {
        string path = Path.Combine(RepoRoot, "ref", "acis-382-stable", "data", "xml", "skills", "2100-2199.xml");
        var skill = XDocument.Load(path).Root!.Elements("skill").First(e => (int?)e.Attribute("id") == SkillCpGaugePotion);
        var table = skill.Elements("table").First(t => (string?)t.Attribute("name") == "#power");
        string[] parts = (table.Value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        return int.Parse(parts[skillLevel - 1], CultureInfo.InvariantCulture);
    }

    static int AcisItemReuseDelayMs(int itemId)
    {
        string path = Path.Combine(RepoRoot, "ref", "acis-382-stable", "data", "xml", "items", "c6-cp-potions.xml");
        var item = XDocument.Load(path).Root!.Elements("item").First(e => (int?)e.Attribute("id") == itemId);
        string? raw = item.Elements("set").FirstOrDefault(s => (string?)s.Attribute("name") == "reuse_delay")
            ?.Attribute("val")?.Value;
        Assert.NotNull(raw);
        return int.Parse(raw, CultureInfo.InvariantCulture);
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

    [Theory]
    [InlineData(CpPotion, 1)]
    [InlineData(GreaterCpPotion, 2)]
    public void Item_skills_row_matches_acis_cp_heal_power(int itemId, int skillLevel)
    {
        int expectedPower = AcisCpHealPower(skillLevel);
        int expectedReuse = AcisItemReuseDelayMs(itemId);

        var catalog = ItemSkillCatalog.LoadDefault();
        Assert.True(catalog.TryGet(itemId, out var use));
        Assert.Equal(expectedReuse, use.ReuseDelayMs);
        var effect = Assert.Single(use.Effects);
        Assert.Equal("cpHeal", effect.Kind);
        Assert.Equal(SkillCpGaugePotion, effect.SkillId);
        Assert.Equal(skillLevel, effect.SkillLevel);
        Assert.Equal(expectedPower, effect.Power);
    }

    [Fact]
    public async Task Cp_potion_restores_acis_cp_amount_and_consumes_one()
    {
        int heal = AcisCpHealPower(1);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (s, p) = await kit.EnterAsync(classId: 18);
        p.MaxCp = Math.Max(p.MaxCp, heal + 10);
        p.CurCp = 0;
        int potion = Grant(kit, p, CpPotion, count: 2);
        int before = p.Inventory!.CountOf(CpPotion);

        Assert.Null(await kit.World.TryUseItemAsync(s, potion, CancellationToken.None));

        Assert.Equal(heal, p.CurCp);
        Assert.Equal(before - 1, p.Inventory.CountOf(CpPotion));
    }

    [Fact]
    public async Task Greater_cp_potion_clamps_at_max_cp()
    {
        int heal = AcisCpHealPower(2);
        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (s, p) = await kit.EnterAsync(classId: 18);
        p.MaxCp = heal - 30;
        p.CurCp = heal - 40;
        int potion = Grant(kit, p, GreaterCpPotion);

        Assert.Null(await kit.World.TryUseItemAsync(s, potion, CancellationToken.None));

        Assert.Equal(p.MaxCp, p.CurCp);
    }

    [Fact]
    public async Task Item_reuse_delay_blocks_second_cp_potion_until_acis_delay_expires()
    {
        int reuseMs = AcisItemReuseDelayMs(CpPotion);
        Assert.True(reuseMs > 0);

        var kit = new NetTestKit(loadTestCombat: LoadTestCombatSettings.Disabled);
        var (s, p) = await kit.EnterAsync(classId: 18);
        p.CurCp = 0;
        int potion = Grant(kit, p, CpPotion, count: 2);

        Assert.Null(await kit.World.TryUseItemAsync(s, potion, CancellationToken.None));
        Assert.Equal(1, p.Inventory!.CountOf(CpPotion));

        Assert.Equal(ZoneWorld.InventoryReuse,
            await kit.World.TryUseItemAsync(s, potion, CancellationToken.None));
        Assert.Equal(1, p.Inventory.CountOf(CpPotion));

        kit.Now = kit.Now.AddMilliseconds(reuseMs + 1);
        p.CurCp = 0;
        Assert.Null(await kit.World.TryUseItemAsync(s, potion, CancellationToken.None));
        Assert.Equal(0, p.Inventory.CountOf(CpPotion));
    }

    [Fact]
    public void Skill_2166_reuse_in_acis_xml_is_documented_separately_from_item_reuse()
    {
        var acis = new AcisSkillXmlIndex(RepoRoot);
        var def = acis.Load(SkillCpGaugePotion, 1);
        Assert.Equal("COMBATPOINTHEAL", def.SkillType);
        Assert.Equal(50, def.ReuseDelayMs);
        Assert.Equal(AcisItemReuseDelayMs(CpPotion), ItemSkillCatalog.LoadDefault().TryGet(CpPotion, out var use)
            ? use.ReuseDelayMs
            : -1);
    }
}