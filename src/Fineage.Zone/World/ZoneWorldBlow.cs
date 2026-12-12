using Fineage.Game;
using Fineage.Zone.Combat;

namespace Fineage.Zone.World;

/// <summary>
/// Mobius blow damage (<c>Formulas.calcBlowDamage</c> / <c>calcBackstabDamage</c>) for any attacker/target pair.
/// The formula itself never asks what kind of pawn it is given: a player and an NPC are resolved into the same
/// <see cref="BlowDamageInput"/> here — P.Atk, P.Def, STR/DEX bonuses, crit-damage mods, shield, traits and the PvP
/// multipliers all come from the entity's own stat source. Pawn-kind branching stops at this resolver, which is the
/// same split Mobius makes in its <c>CreatureStat</c> calculators.
/// </summary>
public sealed partial class ZoneWorld
{
    /// <summary>
    /// Every number Mobius' blow path reads for this pair. Passed straight to
    /// <see cref="ZoneCombat.RollBlowSkill"/>, which is the only place a blow's damage is decided.
    /// </summary>
    internal BlowSkillInput ResolveBlow(ZoneEntity attacker, ZoneEntity target, SkillCombatData combat, int level,
        BlowEffect blow, bool soulshot)
    {
        var a = AttackerBlowStats(attacker, target, soulshot);
        var t = TargetBlowStats(target, attacker);
        // Mobius calcBlowDamage: isPvP = attacker.isPlayable() && target.isPlayable(); calcBackstabDamage narrows the
        // target to isPlayer(). A summon is playable, so only Backstab differs.
        bool pvp = IsPlayable(attacker) &&
                   (blow == BlowEffect.Backstab ? target.Kind == ZoneEntityKind.Player : IsPlayable(target));
        var attackerMods = AttackerStatMods(attacker);
        var targetMods = TargetStatMods(target);
        int magicLevel = combat.MagicLevelAt(level);
        if (magicLevel <= 0)
            magicLevel = attacker.Level;
        return new BlowSkillInput(
            blow, combat.BlowChance, a.DexBonus, a.BlowRateMod, a.Front, a.Behind,
            t.PSkillEvasion, a.PAtk, t.PDef, combat.PowerAt(level), soulshot, a.RandomPercent,
            combat.BaseCritRate, a.StrBonus, t.ShieldRate, t.ShieldDef, a.CritDamageMod,
            ZoneCombat.AttackTraitBonus(a.Weapon, target.DefenceTraits, a.AttackTraits), a.CritDamageAdd,
            combat.FullLethal, combat.HalfLethal, magicLevel, target.Level, target.CurHp,
            Lethalable(target), pvp ? attackerMods.Apply(CombatStat.PvpPhysSkillDmg, 1d) : 1d)
        {
            PvpDefenceMod = pvp ? targetMods.Apply(CombatStat.PvpPhysSkillDef, 1d) : 1d,
            DefenceCritDamageMod = targetMods.Apply(CombatStat.DefCritDamage, 1d),
            DefenceCritDamageAdd = targetMods.Apply(CombatStat.DefCritDamageAdd, 0d),
            DefenceCritRateMod = targetMods.Apply(CombatStat.DefCritRate, 1d),
            DefenceCritRateAdd = targetMods.Apply(CombatStat.DefCritRateAdd, 0d)
        };
    }

    /// <summary>
    /// Mobius <c>isLethalable</c>: a raid / grand boss is immune, everything else can be killed outright. A player is
    /// lethalable (CP and HP both drop to 1 on a full lethal).
    /// </summary>
    internal static bool Lethalable(ZoneEntity target) =>
        target.Kind != ZoneEntityKind.Npc || target.NpcType is not ("RaidBoss" or "GrandBoss");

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
            LethalNotice(attacker, result.Lethal);
        }
        // The Lethal effect of a player victim is a CP/HP write, not damage: Mobius sets CP (half) or CP and HP
        // (full) to 1 after notifyDamageReceived. It travels beside the damage so the barrier applies it to the
        // victim, and the HP part is left out of the damage number.
        int damage = result.Damage + (target.Kind == ZoneEntityKind.Player ? 0 : result.LethalExtra);
        return new SkillHitRoll(damage, (byte)((soulshot ? ZoneCombat.HitFlagSoulshot : 0)
            | (damage <= 0 ? ZoneCombat.HitFlagMiss : 0)
            | (result.Outcome == ZoneCombat.BlowOutcome.Critical ? ZoneCombat.HitFlagCrit : 0)),
            target.Kind == ZoneEntityKind.Player ? result.Lethal : ZoneCombat.LethalOutcome.None);
    }

    static (bool Front, bool Behind) ResolveBlowPosition(ZoneEntity attacker, ZoneEntity target) =>
        (ZoneCombat.IsInFrontOf(attacker.X, attacker.Y, target.X, target.Y, target.Heading),
         ZoneCombat.IsBehind(attacker.X, attacker.Y, target.X, target.Y, target.Heading));

    readonly record struct AttackerBlowNumbers(
        double PAtk, double DexBonus, double StrBonus, double BlowRateMod, double CritDamageMod,
        double CritDamageAdd, int RandomPercent, WeaponType Weapon,
        IReadOnlyDictionary<string, double>? AttackTraits, bool Front, bool Behind);

    /// <summary>Attacker side of a blow: the player stat pipeline or the NPC template folded through its buffs.</summary>
    AttackerBlowNumbers AttackerBlowStats(ZoneEntity attacker, ZoneEntity target, bool soulshot)
    {
        var (front, behind) = ResolveBlowPosition(attacker, target);
        var attackTraits = AttackTraitCatalog.FromAbnormals(attacker.Abnormals.Select(a => (a.Id, a.SkillLevel)));
        var position = ZoneCombat.PositionOf(attacker.X, attacker.Y, target.X, target.Y, target.Heading);
        var positional = SkillStatEffects.CollectPositional(_statEffects, attacker.Abnormals, position);
        if (attacker.Kind == ZoneEntityKind.Player)
        {
            var ps = PlayerStats(attacker);
            var attrs = EffectiveAttributes(attacker);
            // calcBlowDamage halves the positional crit-damage bonus: criticalModPos = ((critDmgPos − 1) / 2) + 1.
            double critDamageMod = positional.IsEmpty
                ? ps.CritDmg
                : ps.CritDmg * ZoneCombat.BlowPositionalCritDamage(positional.Apply(CombatStat.CritDmgPos, 1d));
            return new AttackerBlowNumbers(ps.PAtkPrecise, attrs.DexBonus, attrs.StrBonus, ps.BlowRate,
                critDamageMod, ps.CritDmgAdd, ps.RandomDamage, ps.Weapon, attackTraits, front, behind);
        }
        var mods = StatMods(attacker);
        double npcCritDamageMod = positional.IsEmpty
            ? mods.Apply(CombatStat.CritDmg, 1d)
            : mods.Apply(CombatStat.CritDmg, 1d) * ZoneCombat.BlowPositionalCritDamage(positional.Apply(CombatStat.CritDmgPos, 1d));
        return new AttackerBlowNumbers(
            mods.Apply(CombatStat.PAtk, attacker.PAtk),
            StatBonus(PlayerClasses.StatBonuses, StatSlot.Dex, attacker.Dex),
            StatBonus(PlayerClasses.StatBonuses, StatSlot.Str, attacker.Str),
            mods.Apply(CombatStat.BlowRate, 1d),
            npcCritDamageMod,
            mods.Apply(CombatStat.CritDmgAdd, 0d),
            attacker.RandomDamage,
            AttackTypeWeapon(attacker.AttackType),
            attackTraits, front, behind);
    }

    /// <summary>Mobius <c>isPlayable</c>: a player or a summon (any kind of servitor / pet).</summary>
    internal static bool IsPlayable(ZoneEntity entity) =>
        entity.Kind == ZoneEntityKind.Player || entity.Summon != null;

    /// <summary>Target defence numbers shared by the blow and the physical/magical skill paths.</summary>
    internal TargetBlowNumbers DefenceAgainst(ZoneEntity attacker, ZoneEntity target) =>
        TargetBlowStats(target, attacker);

    internal readonly record struct TargetBlowNumbers(
        double PDef, double PSkillEvasion, double ShieldRate, int ShieldDef);

    /// <summary>Target side of a blow: P.Def, physical-skill evasion and the shield arc, from the target's own source.</summary>
    internal TargetBlowNumbers TargetBlowStats(ZoneEntity target, ZoneEntity attacker)
    {
        if (target.Kind == ZoneEntityKind.Player)
        {
            var ts = PlayerStats(target);
            return new TargetBlowNumbers(ts.PDefPrecise,
                PlayerStatMods(target).Apply(CombatStat.PSkillEvasion, 0d),
                ShieldRateInArc(target, attacker, ts.ShieldRate, ts.ShieldDefAngle), ts.ShieldDef);
        }
        return new TargetBlowNumbers(NpcPDef(target),
            StatMods(target).Apply(CombatStat.PSkillEvasion, 0d),
            ShieldRateInArc(target, attacker, NpcShieldRate(target), 0), target.ShieldDef);
    }

    CombatStatMods AttackerStatMods(ZoneEntity attacker) =>
        attacker.Kind == ZoneEntityKind.Player ? PlayerStatMods(attacker) : StatMods(attacker);

    CombatStatMods TargetStatMods(ZoneEntity target) =>
        target.Kind == ZoneEntityKind.Player ? PlayerStatMods(target) : StatMods(target);

    /// <summary>
    /// Mobius <c>Lethal.onStart</c> on a player victim: a full lethal sets CP and HP to 1, a half lethal sets CP to 1.
    /// Both are direct writes in the Java (after <c>notifyDamageReceived</c>), so they run next to the damage the blow
    /// already dealt, not as another damage packet.
    /// </summary>
    internal static void ApplyLethalOnPlayer(ZoneEntity target, ZoneCombat.LethalOutcome lethal)
    {
        if (target.Kind != ZoneEntityKind.Player || lethal == ZoneCombat.LethalOutcome.None)
            return;
        target.CurCp = 1; // hp-write: Lethal sets CP directly, it is not damage routed through the CP barrier
        if (lethal == ZoneCombat.LethalOutcome.Full)
            target.CurHp = 1; // hp-write: Lethal sets HP directly, it is not damage routed through CP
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
