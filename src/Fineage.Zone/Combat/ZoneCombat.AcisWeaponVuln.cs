using Fineage.Game;

namespace Fineage.Zone.Combat;

public static partial class ZoneCombat
{
    /// <summary>aCis <c>Stats.*_WPN_VULN</c> XML stat keys.</summary>
    public static readonly string[] WeaponVulnStatKeys =
    [
        "bowWpnVuln", "bluntWpnVuln", "daggerWpnVuln", "swordWpnVuln", "dualWpnVuln",
        "dualFistWpnVuln", "poleWpnVuln", "bigSwordWpnVuln", "bigBluntWpnVuln"
    ];

    static readonly Dictionary<string, CombatStat> WeaponVulnStatNames = new(StringComparer.Ordinal)
    {
        ["bowWpnVuln"] = CombatStat.BowWpnVuln,
        ["bluntWpnVuln"] = CombatStat.BluntWpnVuln,
        ["daggerWpnVuln"] = CombatStat.DaggerWpnVuln,
        ["swordWpnVuln"] = CombatStat.SwordWpnVuln,
        ["dualWpnVuln"] = CombatStat.DualWpnVuln,
        ["dualFistWpnVuln"] = CombatStat.DualFistWpnVuln,
        ["poleWpnVuln"] = CombatStat.PoleWpnVuln,
        ["bigSwordWpnVuln"] = CombatStat.BigSwordWpnVuln,
        ["bigBluntWpnVuln"] = CombatStat.BigBluntWpnVuln,
    };

    /// <summary>Mobius <c>defenceTraits</c> keys that overlap aCis weapon vuln stats.</summary>
    public static readonly string[] MobiusWeaponTraitKeys =
        ["sword", "blunt", "dagger", "bow", "pole", "dual", "dualfist", "fist", "etc", "dualdagger"];

    public static bool IsWeaponVulnStatKey(string statKey) => WeaponVulnStatNames.ContainsKey(statKey);

    /// <summary>
    /// aCis <c>Formulas.calcPhysDam</c>: map attacker equipped weapon to <c>Stats.*_WPN_VULN</c>
    /// (<c>Formulas.java:520-561</c>). Unarmed / unknown kinds apply no vuln fold.
    /// </summary>
    public static CombatStat? WeaponVulnStatFor(ItemTemplate? weapon)
    {
        if (weapon is not { Kind: ItemKind.Weapon })
            return null;
        bool twoHand = weapon.BodySlot == BodySlot.LrHand;
        return weapon.WeaponType switch
        {
            WeaponType.Bow => CombatStat.BowWpnVuln,
            WeaponType.Blunt => twoHand ? CombatStat.BigBluntWpnVuln : CombatStat.BluntWpnVuln,
            WeaponType.Dagger => CombatStat.DaggerWpnVuln,
            WeaponType.Dual => CombatStat.DualWpnVuln,
            WeaponType.Fist => CombatStat.DualFistWpnVuln,
            WeaponType.Pole => CombatStat.PoleWpnVuln,
            WeaponType.Sword => twoHand ? CombatStat.BigSwordWpnVuln : CombatStat.SwordWpnVuln,
            _ => null
        };
    }

    /// <summary>
    /// NPC template attack type without item metadata: two-hand big sword/blunt cannot be distinguished here;
    /// use <see cref="WeaponVulnStatFor"/> when the NPC carries an <c>rHand</c> item.
    /// </summary>
    public static CombatStat? WeaponVulnStatFor(WeaponType weapon) => weapon switch
    {
        WeaponType.Bow => CombatStat.BowWpnVuln,
        WeaponType.Blunt => CombatStat.BluntWpnVuln,
        WeaponType.Dagger => CombatStat.DaggerWpnVuln,
        WeaponType.Dual => CombatStat.DualWpnVuln,
        WeaponType.Fist => CombatStat.DualFistWpnVuln,
        WeaponType.Pole => CombatStat.PoleWpnVuln,
        WeaponType.Sword => CombatStat.SwordWpnVuln,
        _ => null
    };

    /// <summary>
    /// aCis <c>Creature.calcStat(Stats.*_WPN_VULN, damage, target, null)</c> after phys damage core.
    /// </summary>
    public static double ApplyWeaponVulnerability(double damage, CombatStat? vulnStat, CombatStatMods targetMods)
    {
        if (damage <= 0 || vulnStat is not { } stat)
            return damage;
        return targetMods.Apply(stat, damage);
    }

    /// <summary>aCis <c>calcBlowDamage</c> always folds <c>Stats.DAGGER_WPN_VULN</c> (<c>Formulas.java:457</c>).</summary>
    public static double ApplyDaggerWeaponVulnerability(double damage, CombatStatMods targetMods) =>
        ApplyWeaponVulnerability(damage, CombatStat.DaggerWpnVuln, targetMods);
}