using Fineage.Game;
using Fineage.Zone.Combat;
using Fineage.Zone.Npcs;
using Xunit;

namespace Fineage.Zone.Tests;

/// <summary>
/// aCis <c>Formulas.calcPhysDam</c> / <c>calcBlowDamage</c> target <c>*_WPN_VULN</c> folds
/// (ref/acis-382-stable/Formulas.java:457, :574-575).
/// </summary>
public sealed class ZoneAcisWeaponVulnTests
{
    [Theory]
    [InlineData(WeaponType.Bow, CombatStat.BowWpnVuln)]
    [InlineData(WeaponType.Sword, CombatStat.SwordWpnVuln)]
    [InlineData(WeaponType.Dagger, CombatStat.DaggerWpnVuln)]
    public void WeaponVulnStatFor_maps_weapon_types(WeaponType weapon, CombatStat expected) =>
        Assert.Equal(expected, ZoneCombat.WeaponVulnStatFor(weapon));

    [Fact]
    public void ApplyWeaponVulnerability_multiplies_folded_mul()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.BowWpnVuln, 'm', [0.5]), 1);
        Assert.Equal(76d, ZoneCombat.ApplyWeaponVulnerability(152, CombatStat.BowWpnVuln, mods), 3);
    }

    [Fact]
    public void ApplyDaggerWeaponVulnerability_always_uses_dagger_stat()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.DaggerWpnVuln, 'm', [0.25]), 1);
        Assert.Equal(25d, ZoneCombat.ApplyDaggerWeaponVulnerability(100, mods), 3);
    }

    [Fact]
    public void RollMelee_applies_acis_weapon_vuln_after_trait_bonus()
    {
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.SwordWpnVuln, 'm', [0.5]), 1);
        var (dmg, _) = ZoneCombat.RollMelee(new Seq(0, 999, 0), 100, 50, 100, 0, 0, 0,
            false, 0, 0, 0, false, 1d, 1d, 1d, 0,
            proximity: 1d, pvpAttackerMultiplier: 1d, mods, CombatStat.SwordWpnVuln);
        Assert.Equal(76, dmg);
    }

    [Fact]
    public void Catalog_dismal_pole_carries_acis_resist_archery_fold()
    {
        // aCis npc 21004 skill 4071 lv5 → bowWpnVuln 0.5 (Resist Archery table #vuln).
        var npc = NpcCatalog.LoadDefault().Get(21004);
        Assert.NotNull(npc.WeaponVulnMul);
        Assert.Equal(0.5, npc.WeaponVulnMul!["bowWpnVuln"], 4);
        var mods = new CombatStatMods();
        mods.Add(new SkillStatFunc(CombatStat.BowWpnVuln, 'm', [0.5]), 1);
        int dmg = ZoneCombat.PhysicalSkillDamage(100, 50, 0, soulshot: false, crit: false,
            weaponTraitBonus: 1d, targetDefenceMods: mods, weaponVulnStat: CombatStat.BowWpnVuln);
        Assert.Equal(76, dmg);
    }

    sealed class Seq : Random
    {
        readonly Queue<int> _q;
        public Seq(params int[] values) => _q = new Queue<int>(values);
        public override int Next() => _q.Count > 0 ? _q.Dequeue() : 0;
        public override int Next(int maxValue) => Next() % Math.Max(1, maxValue);
        public override int Next(int minValue, int maxValue) => minValue + (Next() % Math.Max(1, maxValue - minValue));
    }
}