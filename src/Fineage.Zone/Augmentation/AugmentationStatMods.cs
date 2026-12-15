using Fineage.Game;

namespace Fineage.Zone.Augmentation;

/// <summary>Fold equipped item augmentation stat rows into gear bases.</summary>
public static class AugmentationStatMods
{
    /// <summary>
    /// One resolution rule for every augmentation fold (#2201/#1264): an equipped augmented piece whose
    /// option cannot be resolved from the loaded catalog is missing data and fails loud — never a silent
    /// zero bonus or a Warn-and-skip. The message names the option, the item and the catalog path.
    /// </summary>
    static AugmentOptionDefinition? ResolveOption(AugmentationCatalog catalog, ItemInstance item, int optionId)
    {
        if (optionId <= 0)
            return null;
        if (!catalog.IsLoaded)
        {
            throw new InvalidOperationException(
                $"Augmentation option {optionId} on item {item.ItemId} cannot be resolved: " +
                "the augmentation catalog is not loaded (data/augmentation/options.json missing or empty).");
        }

        if (!catalog.TryGetOption(optionId, out var opt))
        {
            throw new InvalidOperationException(
                $"Augmentation option {optionId} on item {item.ItemId} is missing from " +
                "data/augmentation/options.json.");
        }

        return opt;
    }

    public static PlayerGearBases Apply(PlayerGearBases gear, PlayerInventory? inventory, AugmentationCatalog catalog)
    {
        if (inventory == null)
            return gear;

        double pAtk = gear.PAtk;
        double mAtk = gear.MAtk;
        double pDef = gear.PDef;
        double mDef = gear.MDef;
        double pSpd = gear.PAtkSpd;
        int crit = gear.CritRate;

        foreach (var item in inventory.Items)
        {
            if (!item.IsEquipped || !AugmentationRules.IsAugmented(item))
                continue;
            ApplyOption(catalog, item, item.Option1, ref pAtk, ref mAtk, ref pDef, ref mDef, ref pSpd, ref crit);
            ApplyOption(catalog, item, item.Option2, ref pAtk, ref mAtk, ref pDef, ref mDef, ref pSpd, ref crit);
        }

        return gear with
        {
            PAtk = pAtk,
            MAtk = mAtk,
            PDef = pDef,
            MDef = mDef,
            PAtkSpd = pSpd,
            CritRate = crit
        };
    }

    static void ApplyOption(
        AugmentationCatalog catalog,
        ItemInstance item,
        int optionId,
        ref double pAtk,
        ref double mAtk,
        ref double pDef,
        ref double mDef,
        ref double pSpd,
        ref int crit)
    {
        var opt = ResolveOption(catalog, item, optionId);
        if (opt == null)
            return;

        foreach (var row in opt.Stats)
        {
            if (row.Kind != "add")
                continue;
            switch (row.Stat.ToLowerInvariant())
            {
                case "patk": pAtk += row.Val; break;
                case "matk": mAtk += row.Val; break;
                case "pdef": pDef += row.Val; break;
                case "mdef": mDef += row.Val; break;
                case "patkspd": pSpd += row.Val; break;
                case "critrate": crit += (int)Math.Round(row.Val); break;
            }
        }
    }

    /// <summary>
    /// Flat maxima bonuses from equipped augmentation options (Mobius
    /// <c>&lt;add stat="maxHp|maxMp|maxCp"&gt;</c>). Fractional Mobius values truncate per
    /// <c>(int) calcStat(...)</c>, so each option contributes <c>(int) val</c>.
    /// </summary>
    public static (int Hp, int Mp, int Cp) MaxVitalsBonuses(PlayerInventory? inventory, AugmentationCatalog catalog)
    {
        if (inventory == null)
            return (0, 0, 0);

        int hp = 0;
        int mp = 0;
        int cp = 0;
        foreach (var item in inventory.Items)
        {
            if (!item.IsEquipped || !AugmentationRules.IsAugmented(item))
                continue;
            (hp, mp, cp) = AddOptionVitals(catalog, item, item.Option1, hp, mp, cp);
            (hp, mp, cp) = AddOptionVitals(catalog, item, item.Option2, hp, mp, cp);
        }

        return (hp, mp, cp);
    }

    static (int Hp, int Mp, int Cp) AddOptionVitals(
        AugmentationCatalog catalog, ItemInstance item, int optionId, int hp, int mp, int cp)
    {
        var opt = ResolveOption(catalog, item, optionId);
        if (opt == null)
            return (hp, mp, cp);

        foreach (var row in opt.Stats)
        {
            if (row.Kind != "add")
                continue;
            switch (row.Stat.ToLowerInvariant())
            {
                case "maxhp": hp += (int)row.Val; break;
                case "maxmp": mp += (int)row.Val; break;
                case "maxcp": cp += (int)row.Val; break;
            }
        }

        return (hp, mp, cp);
    }

    public static void CollectGearSkills(PlayerInventory? inventory, AugmentationCatalog catalog, IDictionary<int, int> target)
    {
        if (inventory == null)
            return;

        foreach (var item in inventory.Items)
        {
            if (!item.IsEquipped)
                continue;
            AddSkills(catalog, item, item.Option1, target);
            AddSkills(catalog, item, item.Option2, target);
        }
    }

    static void AddSkills(AugmentationCatalog catalog, ItemInstance item, int optionId, IDictionary<int, int> target)
    {
        var opt = ResolveOption(catalog, item, optionId);
        if (opt == null)
            return;

        foreach (var sk in opt.Skills)
            PutSkill(target, sk.SkillId, sk.Level);

        // Mobius carries the augment skill on the option itself (OptionData active_skill);
        // in our data the skill lives in the skillmap for the same option id, so read it here
        // only after ResolveOption has proven the option exists (all skillmap ids are options).
        if (catalog.TryGetSkillMap(optionId, out var map) && map.SkillId > 0)
            PutSkill(target, map.SkillId, map.SkillLevel);
    }

    static void PutSkill(IDictionary<int, int> target, int skillId, int level)
    {
        if (!target.TryGetValue(skillId, out int have) || level > have)
            target[skillId] = level;
    }
}
