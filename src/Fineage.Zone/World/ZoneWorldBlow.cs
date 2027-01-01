using Fineage.Game;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius blow damage (<c>Formulas.calcBlowDamage</c> / <c>calcBackstabDamage</c>) for any attacker/target pair.
/// The formula itself never asks what kind of pawn it is given: a player and an NPC are resolved into the same
/// <see cref="BlowDamageInput"/> here — P.Atk, P.Def, STR/DEX bonuses, crit-damage mods, shield, traits and the PvP
/// multipliers all come from <see cref="BlowNumbers"/>, which is the one place the pawn-kind stat split exists.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// Every blow-relevant number of one pawn, already through that pawn's own stat source:
    /// <list type="bullet">
    /// <item>Player — <see cref="PlayerStats"/>: the layered pipeline (template + henna → gear/enchant →
    /// Mobius formulas → abnormals/passives/weight/grade/death). Its precise getters already carry the mods, so
    /// nothing is applied here twice.</item>
    /// <item>NPC — the template value folded through <see cref="StatMods"/> (abnormals only: Mobius <c>calcStat</c>
    /// for a non-playable), with STR/DEX through the same base-stat bonus table players use.</item>
    /// </list>
    /// Mobius reaches the identical numbers through one <c>CreatureStat</c>/<c>calcStat</c> call for both kinds; Fineage
    /// keeps two stat sources (a player's line is layered, an NPC's is a template row), so the selector that picks the
    /// right one for a pawn lives here and nowhere else. Do not read <c>PlayerStats</c> or <c>StatMods</c> directly in
    /// this file.
    /// </summary>
    readonly record struct BlowNumbers(
        double PAtk, double PDef, double DexBonus, double StrBonus, double BlowRateMod, double CritDamageMod,
        double CritDamageAdd, int RandomPercent, WeaponType Weapon, double ShieldRate, int ShieldDef,
        int ShieldDefAngle,
        /// <summary>
        /// The pawn's own <see cref="CombatStatMods"/> layer (player abnormals+passives+gear flow, NPC abnormals), so the
        /// blow path can read a stat the numbers above do not already fold (PvP skill damage, crit-rate/evasion) without
        /// asking again which stat source the pawn uses.
        /// </summary>
        CombatStatMods Mods);

    BlowNumbers NumbersOf(ZoneEntity pawn)
    {
        if (pawn.Kind == ZoneEntityKind.Player)
        {
            var ps = PlayerStats(pawn);
            var attrs = EffectiveAttributes(pawn);
            return new BlowNumbers(ps.PAtkPrecise, ps.PDefPrecise, attrs.DexBonus, attrs.StrBonus, ps.BlowRate,
                ps.CritDmg, ps.CritDmgAdd, ps.RandomDamage, ps.Weapon, ps.ShieldRate, ps.ShieldDef,
                ps.ShieldDefAngle, PlayerStatMods(pawn));
        }
        var mods = StatMods(pawn);
        return new BlowNumbers(
            mods.Apply(CombatStat.PAtk, pawn.PAtk),
            NpcPDef(pawn),
            StatBonus(PlayerClasses.StatBonuses, StatSlot.Dex, pawn.Dex),
            StatBonus(PlayerClasses.StatBonuses, StatSlot.Str, pawn.Str),
            mods.Apply(CombatStat.BlowRate, 1d),
            mods.Apply(CombatStat.CritDmg, 1d),
            mods.Apply(CombatStat.CritDmgAdd, 0d),
            pawn.RandomDamage,
            AttackTypeWeapon(pawn.AttackType),
            NpcShieldRate(pawn),
            pawn.ShieldDef,
            0,
            mods);
    }

    /// <summary>
    /// Every number Mobius' blow path reads for this pair. Passed straight to
    /// <see cref="ZoneCombat.RollBlowSkill"/>, which is the only place a blow's damage is decided.
    /// </summary>
    internal BlowSkillInput ResolveBlow(ZoneEntity attacker, ZoneEntity target, SkillCombatData combat, int level,
        BlowEffect blow, bool soulshot)
    {
        var a = AttackerBlowStats(attacker, target);
        var t = TargetBlowStats(target, attacker);
        // Mobius calcBlowDamage: isPvP = attacker.isPlayable() && target.isPlayable(); calcBackstabDamage narrows the
        // target to isPlayer(). A summon is playable, so only Backstab differs.
        bool targetPlayable = blow == BlowEffect.Backstab
            ? target.Kind == ZoneEntityKind.Player
            : IsPlayable(target);
        bool pvp = ZoneCombat.PlayableVsPlayable(IsPlayable(attacker), targetPlayable);
        double pvpAtkMul = ZoneCombat.PvpAttackerDamageMultiplier(
            PvpAttackerMods(attacker), ZoneCombat.PvpDamageChannel.PhysicalSkill, pvp);
        int magicLevel = combat.MagicLevelAt(level);
        if (magicLevel <= 0)
            magicLevel = attacker.Level;
        bool raidRelated = target.Kind == ZoneEntityKind.Npc
            && (target.NpcType is "RaidBoss" or "GrandBoss" || target.RaidMinion);
        return new BlowSkillInput(
            blow, combat.BlowChance, attacker.Dex, a.Mods, a.Front, a.Behind,
            t.PSkillEvasion, a.PAtk, t.PDef, combat.PowerAt(level), soulshot, a.RandomPercent,
            combat.BaseCritRate, a.StrBonus, t.ShieldRate, t.ShieldDef, a.CritDamageMod,
            ZoneCombat.AttackTraitBonus(a.Weapon, target.DefenceTraits, a.AttackTraits), a.CritDamageAdd,
            combat.FullLethalAt(level), combat.HalfLethalAt(level), magicLevel, target.Level, attacker.Level,
            target.CurHp, raidRelated, target.NpcType == "Door", target.NpcId, pvpAtkMul)
        {
            TargetDefenceMods = t.Mods,
            PvpDefenceMod = pvp ? t.Mods.Apply(CombatStat.PvpPhysSkillDef, 1d) : 1d,
            DefenceCritDamageMod = t.Mods.Apply(CombatStat.DefCritDamage, 1d),
            DefenceCritDamageAdd = t.Mods.Apply(CombatStat.DefCritDamageAdd, 0d),
            DefenceCritRateMod = t.Mods.Apply(CombatStat.DefCritRate, 1d),
            DefenceCritRateAdd = t.Mods.Apply(CombatStat.DefCritRateAdd, 0d)
        };
    }

    /// <summary>
    /// One blow against <paramref name="target"/> from any caster. This is the single blow entry point: the player
    /// cast path and the NPC cast path both land here, so a monster's Mortal Blow and a dagger's Backstab run the
    /// same Mobius code with different stats.
    /// </summary>
    internal SkillHitRoll RollBlow(ZoneEntity attacker, ZoneEntity target, SkillCombatData combat, int level,
        BlowEffect blow, bool soulshot)
    {
        var result = ZoneCombat.RollBlowSkill(Rng(_combatRandom, attacker),
            ResolveBlow(attacker, target, combat, level, blow, soulshot));
        if (!result.Landed)
        {
            var (front, behind) = ResolveBlowPosition(attacker, target);
            ZoneHotPathLogs.SkillBlowFailed(combat.SkillId, front, behind);
        }
        // Mobius sendDamageMessage goes to the acting player only; an NPC caster has no client to tell.
        if (attacker.Session != null)
        {
            if (result.Evaded)
                ShotNotice(attacker.Session, SysMsgSkillDodged, $"{target.Name} dodges the attack.");
            if (result.Outcome == ZoneCombat.BlowOutcome.Critical)
                ShotNotice(attacker.Session, SysMsgCriticalHit, "Critical hit!");
            AnnounceLethal(attacker, result.Lethal);
        }
        // Lethal is an outcome, never HP folded into the damage total: Mobius writes it on the victim after
        // notifyDamageReceived (Lethal.java:76-106), and what it writes depends only on the victim kind, so the
        // barrier applies it through ApplyLethalOutcome. A blow that did not land still rolls its Lethal row.
        return new SkillHitRoll(result.Damage, (byte)((soulshot ? ZoneCombat.HitFlagSoulshot : 0)
            | (result.Damage <= 0 ? ZoneCombat.HitFlagMiss : 0)
            | (result.Outcome == ZoneCombat.BlowOutcome.Critical ? ZoneCombat.HitFlagCrit : 0)),
            result.Lethal);
    }

    static (bool Front, bool Behind) ResolveBlowPosition(ZoneEntity attacker, ZoneEntity target) =>
        (ZoneCombat.IsInFrontOf(attacker.X, attacker.Y, target.X, target.Y, target.Heading),
         ZoneCombat.IsBehind(attacker.X, attacker.Y, target.X, target.Y, target.Heading));

    readonly record struct AttackerBlowNumbers(
        double PAtk, double DexBonus, double StrBonus, double BlowRateMod, double CritDamageMod,
        double CritDamageAdd, int RandomPercent, WeaponType Weapon,
        IReadOnlyDictionary<string, double>? AttackTraits, bool Front, bool Behind, CombatStatMods Mods);

    /// <summary>Attacker side of a blow from <see cref="NumbersOf"/>, plus the positional crit-damage fold.</summary>
    AttackerBlowNumbers AttackerBlowStats(ZoneEntity attacker, ZoneEntity target)
    {
        var (front, behind) = ResolveBlowPosition(attacker, target);
        var n = NumbersOf(attacker);
        // calcBlowDamage halves the positional crit-damage bonus: criticalModPos = ((critDmgPos − 1) / 2) + 1.
        var position = ZoneCombat.PositionOf(attacker.X, attacker.Y, target.X, target.Y, target.Heading);
        var positional = attacker.Kind == ZoneEntityKind.Player
            ? PlayerSwingPositionalMods(attacker, position)
            : SkillStatEffects.CollectPositional(_statEffects, attacker.Abnormals, position) ?? CombatStatMods.None;
        double critDamageMod = positional.IsEmpty
            ? n.CritDamageMod
            : n.CritDamageMod * ZoneCombat.BlowPositionalCritDamage(positional.Apply(CombatStat.CritDmgPos, 1d));
        return new AttackerBlowNumbers(n.PAtk, n.DexBonus, n.StrBonus, n.BlowRateMod, critDamageMod,
            n.CritDamageAdd, n.RandomPercent, n.Weapon,
            AttackTraitCatalog.FromAbnormals(attacker.Abnormals.Select(a => (a.Id, a.SkillLevel))), front, behind,
            n.Mods);
    }

    /// <summary>Mobius <c>isPlayable</c>: a player or a summon (any kind of servitor / pet).</summary>
    internal static bool IsPlayable(ZoneEntity entity) =>
        entity.Kind == ZoneEntityKind.Player || entity.Summon != null;

    /// <summary>
    /// PvP damage bonuses for aCis <c>attacker.calcStat(PVP_*_DMG)</c>: the credited player owner's folded mods for
    /// playables (Mobius <c>Summon.asPlayer</c> / aCis <c>L2Summon.getOwner()</c> stat calculators), else NPC abnormals.
    /// </summary>
    internal CombatStatMods PvpAttackerMods(ZoneEntity attacker) =>
        CreditOf(attacker).Kind == ZoneEntityKind.Player
            ? PlayerStatMods(CreditOf(attacker))
            : StatMods(attacker);

    static bool PlayableVsPlayableFor(ZoneEntity attacker, ZoneEntity target) =>
        ZoneCombat.PlayableVsPlayable(IsPlayable(attacker), IsPlayable(target));

    /// <summary>Target defence numbers shared by the blow and the physical/magical skill paths.</summary>
    internal TargetBlowNumbers DefenceAgainst(ZoneEntity attacker, ZoneEntity target) =>
        TargetBlowStats(target, attacker);

    internal readonly record struct TargetBlowNumbers(
        double PDef, double PSkillEvasion, double ShieldRate, int ShieldDef, CombatStatMods Mods);

    /// <summary>Target side of a blow from <see cref="NumbersOf"/>, plus the shield arc against this attacker.</summary>
    internal TargetBlowNumbers TargetBlowStats(ZoneEntity target, ZoneEntity attacker)
    {
        var n = NumbersOf(target);
        double pSkillEvasion = n.Mods.Apply(CombatStat.PSkillEvasion, 0d);
        return new TargetBlowNumbers(n.PDef, pSkillEvasion,
            ShieldRateInArc(target, attacker, n.ShieldRate, n.ShieldDefAngle), n.ShieldDef, n.Mods);
    }

    /// <summary>
    /// Mobius <c>AttackType</c> → the <c>WeaponType</c> keys <c>defenceTraits</c> use, so an NPC's sword gets the same
    /// weapon-trait multiplier a player's sword gets. An empty attackType is not a weapon: no trait bonus.
    /// </summary>
    internal static WeaponType AttackTypeWeapon(string attackType) => attackType.ToUpperInvariant() switch
    {
        "SWORD" => WeaponType.Sword,
        "BLUNT" => WeaponType.Blunt,
        "DAGGER" => WeaponType.Dagger,
        "BOW" => WeaponType.Bow,
        "POLE" => WeaponType.Pole,
        "DUAL" => WeaponType.Dual,
        "FIST" or "DUALFIST" => WeaponType.Fist,
        "ETC" => WeaponType.Etc,
        _ => WeaponType.None
    };
}
