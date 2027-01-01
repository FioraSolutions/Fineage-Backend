namespace Fineage.Game;

/// <summary>
/// Static item definition. Ids, names, and the stats used here were checked against
/// L2J Mobius Interlude and written in this shape; they are not Mobius data files.
/// </summary>
public sealed record ItemTemplate(
    int Id,
    string Name,
    ItemKind Kind,
    BodySlot BodySlot,
    string Icon,
    WeaponType WeaponType = WeaponType.None,
    ArmorType ArmorType = ArmorType.None,
    EtcItemType EtcType = EtcItemType.None,
    bool MagicWeapon = false,
    bool Stackable = false,
    int PDef = 0,
    CrystalGrade Crystal = CrystalGrade.None,
    EquipRequirement? Equip = null,
    int CrystalCount = 0,
    bool Enchantable = false,
    EnchantScroll? Scroll = null,
    int ReferencePrice = 0,
    int Weight = 0,
    bool Sellable = true,
    int PAtk = 0,
    int MAtk = 0,
    int PAtkSpd = 0,
    int CritRate = 0,
    int AttackRange = 0,
    int RandomDamage = 0,
    int MDef = 0,
    /// <summary>Mobius jewel/armor <c>add stat="maxMp"</c> while equipped.</summary>
    int MaxMp = 0,
    /// <summary>Mobius item <c>add stat="maxHp"</c> while equipped (rare on jewelry).</summary>
    int MaxHp = 0,
    /// <summary>Mobius item <c>add stat="maxCp"</c> while equipped.</summary>
    int MaxCp = 0,
    int Soulshots = 0,
    int ShieldDef = 0,
    int ShieldRate = 0,
    int ShieldEvasionPenalty = 0,
    bool IsSoulshot = false,
    CrystalGrade ShotGrade = CrystalGrade.None,
    int Spiritshots = 0,
    bool IsSpiritshot = false,
    bool IsBlessedSpiritshot = false,
    /// <summary>aCis weapon <c>mp_consume</c>: bow shots pay this much MP per swing (<c>weaponItem.getMpConsume()</c>).</summary>
    int MpConsume = 0,
    bool QuestItem = false,
    /// <summary>Mobius <c>for_npc</c>: only monsters or pets use it (monster weapons, pet gear).</summary>
    bool ForNpc = false,
    /// <summary>Mobius "A temporary item for Kamex": a developer leftover with test stats, never obtainable.</summary>
    bool Temporary = false,
    /// <summary>aCis datapack <c>&lt;set name="is_dropable"</c>; augmented items still never drop on death.</summary>
    bool Dropable = true,
    /// <summary>aCis <c>is_tradable</c>; augmented items still never trade at instance level.</summary>
    bool Tradeable = true,
    /// <summary>aCis <c>is_destroyable</c>; quest items are not destroyable.</summary>
    bool Destroyable = true,
    /// <summary>aCis <c>is_depositable</c>; clan/freight also require tradable non-shadow instances.</summary>
    bool Depositable = true,
    /// <summary>aCis shadow rental weapon template (instance <see cref="ItemInstance.ShadowMana"/> when timed).</summary>
    bool Shadow = false)
{
    /// <summary>Mobius quest tab / non-tradable quest gear: use <see cref="Tradeable"/> at parse time.</summary>
    public bool CanDropTradeStore => Tradeable;

    public bool Equippable => BodySlot != global::Fineage.Game.BodySlot.None;

    /// <summary>Mobius reference price. Sell price is this value divided by 2.</summary>
    public bool CanSell => Sellable && !QuestItem && ReferencePrice / 2 >= 1;
}
