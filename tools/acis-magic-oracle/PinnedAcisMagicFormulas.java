// Pinned excerpt from ref/acis-382-stable/Formulas.java (pin sha256=bc764f1e9b8ef5f8302b2e1429364606b1c792cf241fe5bfe315e49844080461)
// calcMagicSuccess fail-rate assembly, calcMCrit, calcMagicDam player failure + mcrit branches.

public final class PinnedAcisMagicFormulas {

    public static int calcMagicFailRatePermyriad(
            int targetLevel,
            int attackerLevel,
            int skillMagicLevel,
            int levelDepend,
            boolean expertiseWeaponPenalty) {
        int casterMl = skillMagicLevel > 0 ? skillMagicLevel : attackerLevel;
        int lvlDifference = targetLevel - (casterMl + levelDepend);
        double rate = 100;
        if (lvlDifference > 0)
            rate = Math.pow(1.166, lvlDifference) * 100;
        if (expertiseWeaponPenalty)
            rate += 6000;
        return (int) Math.min(rate, 9900);
    }

    public static boolean calcMagicSuccess(
            int targetLevel,
            int attackerLevel,
            int skillMagicLevel,
            int levelDepend,
            boolean expertiseWeaponPenalty,
            int rollTenThousands) {
        int rate = calcMagicFailRatePermyriad(
                targetLevel, attackerLevel, skillMagicLevel, levelDepend, expertiseWeaponPenalty);
        return rollTenThousands > rate;
    }

    public static boolean calcMCrit(int mRate, int rollPermille) {
        return mRate > rollPermille;
    }

    public static double calcMagicDamCore(double mAtk, double mDef, double power) {
        return 91 * Math.sqrt(mAtk) / mDef * power;
    }

    public enum MagicOutcome {
        NORMAL,
        CRITICAL,
        HALF_FAIL,
        RESISTED
    }

  /** Player caster failure branch + mcrit (magic failures enabled). */
    public static MagicOutcome resolveOutcome(
            boolean casterIsPlayer,
            int targetLevel,
            int attackerLevel,
            int skillMagicLevel,
            int levelDepend,
            boolean expertiseWeaponPenalty,
            boolean mcrit,
            int successRollTenThousands,
            Integer secondSuccessRollTenThousands) {
        if (!calcMagicSuccess(
                targetLevel,
                attackerLevel,
                skillMagicLevel,
                levelDepend,
                expertiseWeaponPenalty,
                successRollTenThousands)) {
            if (casterIsPlayer) {
                int second =
                        secondSuccessRollTenThousands == null
                                ? successRollTenThousands
                                : secondSuccessRollTenThousands;
                if (calcMagicSuccess(
                                targetLevel,
                                attackerLevel,
                                skillMagicLevel,
                                levelDepend,
                                expertiseWeaponPenalty,
                                second)
                        && targetLevel - attackerLevel <= 9)
                    return MagicOutcome.HALF_FAIL;
                return MagicOutcome.RESISTED;
            }
            return MagicOutcome.NORMAL;
        }
        if (mcrit)
            return MagicOutcome.CRITICAL;
        return MagicOutcome.NORMAL;
    }

    public static int damageAfterOutcome(double baseDamage, MagicOutcome outcome) {
        double damage = baseDamage;
        switch (outcome) {
            case HALF_FAIL -> damage /= 2;
            case RESISTED -> damage = 1;
            case CRITICAL -> damage *= 4;
            default -> { }
        }
        return Math.max(0, (int) damage);
    }
}