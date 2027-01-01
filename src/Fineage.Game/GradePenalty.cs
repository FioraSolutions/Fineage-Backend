namespace Fineage.Game;

/// <summary>
/// aCis Interlude C6 grade expertise penalty (pinned
/// <c>ref/acis-382-stable/java/grade-penalty/L2PcInstance-refreshExpertisePenalty-excerpt.java</c>).
/// <para>
/// Weapon penalty is a boolean: any equipped weapon above <see cref="Expertise"/> index sets weapon penalty and applies
/// accuracy −20 plus right-hand weapon SA suppression while active (stat fold + gear-skills listener).
/// Armor penalty is a piece count 0–4 (full-body armor counts as 2), capped at <see cref="MaxArmorPieces"/>;
/// each piece applies run speed and cast speed ×0.84 and evasion −2 per piece (folded in the zone via
/// <c>FoldExpertisePenalty</c>, not skill 4267 funcs — aCis XML has no funcs on 4267).
/// </para>
/// </summary>
public readonly record struct GradePenalty(int Weapon, int Armor)
{
    public const int SkillId = 4267;
    public const int MaxArmorPieces = 4;

    /// <summary>aCis <c>Math.pow(0.84, armorPenalty)</c> on run speed and magic attack speed.</summary>
    public const double ArmorSpeedFactorPerPiece = 0.84;

    /// <summary>aCis weapon penalty flat accuracy reduction.</summary>
    public const int WeaponAccuracyPenalty = 20;

    /// <summary>aCis armor penalty flat evasion per equipped over-grade piece.</summary>
    public const int ArmorEvasionPerPiece = 2;

    /// <summary>
    /// Marker level for skill 4267 / protocol when any penalty is active (aCis always adds 4267 at level 1).
    /// UserInfo still exposes separate weapon (0/1) and armor (0–4) counts.
    /// </summary>
    public int SkillLevel => Weapon > 0 || Armor > 0 ? 1 : 0;

    public static double ArmorSpeedMultiplier(int armorPieceCount) =>
        armorPieceCount <= 0 ? 1d : Math.Pow(ArmorSpeedFactorPerPiece, armorPieceCount);

    public static int ArmorEvasionSub(int armorPieceCount) => ArmorEvasionPerPiece * armorPieceCount;

    /// <summary>
    /// Computes penalty from worn items vs <paramref name="expertiseIndex"/> (aCis <c>getExpertiseIndex()</c> /
    /// Expertise skill 239 level). <paramref name="expertiseBonus"/> raises the allowed crystal rank (Mobius
    /// <c>_expertisePenaltyBonus</c> on heroes and similar).
    /// </summary>
    public static GradePenalty Compute(
        IEnumerable<ItemInstance> items,
        int expertiseIndex,
        int expertiseBonus,
        bool enabled)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (!enabled)
            return default;

        int allowedCrystal = expertiseIndex + expertiseBonus;
        bool weaponPenalty = false;
        int armorPenalty = 0;
        foreach (var item in items)
        {
            if (!item.IsEquipped || item.Template.EtcType == EtcItemType.Arrow)
                continue;

            int crystal = (int)item.Template.Crystal;
            if (crystal <= allowedCrystal)
                continue;

            if (item.Template.Kind == ItemKind.Weapon)
                weaponPenalty = true;
            else
                armorPenalty += item.Template.BodySlot == BodySlot.FullArmor ? 2 : 1;
        }

        armorPenalty = Math.Clamp(armorPenalty, 0, MaxArmorPieces);
        return new GradePenalty(weaponPenalty ? 1 : 0, armorPenalty);
    }
}