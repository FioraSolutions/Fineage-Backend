import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Self-contained oracle for pinned ref/acis-382-stable/Formulas.java debuff land-rate
 * (calcSkillSuccess / calcEffectSuccess). Regenerate goldens:
 *   javac tools/acis-debuff-land-oracle/AcisDebuffLandOracle.java
 *   java -cp tools/acis-debuff-land-oracle AcisDebuffLandOracle > data/acis-debuff-land-goldens.json
 */
public final class AcisDebuffLandOracle {
    static final int MAX = 100;
    static final double[] CON_BONUS = new double[MAX];
    static final double[] MEN_BONUS = new double[MAX];
    static final double[] SQRT_CON = new double[MAX];
    static final double[] SQRT_MEN = new double[MAX];

    static {
        for (int i = 0; i < MAX; i++) {
            CON_BONUS[i] = Math.floor(Math.pow(1.03, i - 27.632) * 100 + .5d) / 100;
            MEN_BONUS[i] = Math.floor(Math.pow(1.01, i - (-0.06)) * 100 + .5d) / 100;
            SQRT_CON[i] = Math.sqrt(CON_BONUS[i]);
            SQRT_MEN[i] = Math.sqrt(MEN_BONUS[i]);
        }
    }

    static double statMod(String type, int con, int men) {
        if (type == null) return 1;
        double m = 1;
        switch (type) {
            case "STUN", "BLEED", "POISON" -> m = 2 - SQRT_CON[clamp(con)];
            case "SLEEP", "DEBUFF", "WEAKNESS", "ERASE", "ROOT", "MUTE", "FEAR", "BETRAY", "CONFUSION",
                 "AGGREDUCE_CHAR", "PARALYZE" -> m = 2 - SQRT_MEN[clamp(men)];
            default -> {}
        }
        return Math.max(0, m);
    }

    static int clamp(int v) {
        if (v < 0) return 0;
        if (v >= MAX) return MAX - 1;
        return v;
    }

    static double levelMod(int levelDepend, int magicLevel, int attackerLevel, int targetLevel) {
        if (levelDepend == 0) return 1;
        int ml = magicLevel > 0 ? magicLevel : attackerLevel;
        int delta = ml + levelDepend - targetLevel;
        return 1 + (delta < 0 ? 0.01 : 0.005) * delta;
    }

    static double matkMod(double mAtk, double mDef, boolean magic, boolean bss) {
        if (!magic) return 1;
        double val = mAtk;
        if (bss) val = mAtk * 4.0;
        return (Math.sqrt(Math.max(0, val)) / Math.max(1, mDef)) * 11.0;
    }

    static double landChance(
            double base,
            String type,
            boolean magic,
            int atkLvl,
            int tgtLvl,
            int magicLvl,
            int lvlDep,
            int con,
            int men,
            double mAtk,
            double mDef,
            boolean bss,
            boolean ignoreResists,
            double vuln,
            byte shld) {
        if (shld == 2) return 0;
        if ("CANCEL".equals(type)) return 100;
        if (type == null) return Math.min(100, Math.max(0, base));
        if (ignoreResists) return Math.min(100, Math.max(0, base));
        double rate = base * statMod(type, con, men) * vuln
                * matkMod(mAtk, mDef, magic, bss)
                * levelMod(lvlDep, magicLvl, atkLvl, tgtLvl);
        return Math.max(1, Math.min(rate, 99));
    }

    static Map<String, Object> caseRow(String name, double expected, Object... kv) {
        Map<String, Object> m = new LinkedHashMap<>();
        m.put("name", name);
        m.put("expectedChance", round2(expected));
        for (int i = 0; i + 1 < kv.length; i += 2)
            m.put(String.valueOf(kv[i]), kv[i + 1]);
        return m;
    }

    static double round2(double v) {
        return Math.round(v * 100.0) / 100.0;
    }

    public static void main(String[] args) {
        List<Map<String, Object>> rows = new ArrayList<>();
        rows.add(caseRow("4038_npc_vs_player80_lvl1", landChance(80, "DEBUFF", true, 36, 80, 10, 1, 43, 25,
                120, 400, false, false, 1, (byte) 0), "skillId", 4038));
        rows.add(caseRow("1206_low_ml_vs80_levelDepend2", landChance(80, "DEBUFF", true, 36, 80, 14, 2, 43, 25,
                90, 400, false, false, 1, (byte) 0), "skillId", 1206));
        rows.add(caseRow("1290_blizzard_per_effect", landChance(80, "DEBUFF", true, 80, 80, 70, 0, 43, 40,
                600, 350, false, false, 1, (byte) 0), "skillId", 1290));
        rows.add(caseRow("bss_doubles_inside_sqrt", landChance(80, "DEBUFF", true, 80, 80, 70, 1, 43, 40,
                200, 200, true, false, 1, (byte) 0)));
        rows.add(caseRow("sps_same_as_none_land_mod", landChance(80, "DEBUFF", true, 80, 80, 70, 1, 43, 40,
                200, 200, false, false, 1, (byte) 0)));
        rows.add(caseRow("ignore_resists_base_only", landChance(80, "DEBUFF", true, 80, 80, 70, 2, 43, 40,
                50, 900, true, true, 0.5, (byte) 0)));
        rows.add(caseRow("vuln_poison_resist_70pct", landChance(80, "POISON", true, 80, 80, 70, 1, 43, 40,
                200, 200, false, false, 0.7, (byte) 0)));
        rows.add(caseRow("perfect_shield_blocks", landChance(80, "DEBUFF", true, 80, 80, 70, 1, 43, 40,
                200, 200, false, false, 1, (byte) 2)));
        rows.add(caseRow("clamp_min_1", landChance(1, "DEBUFF", true, 1, 80, 1, 2, 43, 40,
                10, 900, false, false, 0.01, (byte) 0)));
        rows.add(caseRow("clamp_max_99", landChance(99, "DEBUFF", true, 80, 1, 70, 2, 43, 20,
                900, 50, true, false, 2, (byte) 0)));
        rows.add(caseRow("npc_spirit_mAtk_x2_no_bss", landChance(80, "DEBUFF", true, 36, 80, 10, 1, 43, 25,
                240, 400, false, false, 1, (byte) 0), "note", "mAtk already ×2"));
        rows.add(caseRow("cubic_own_mAtk_not_owner", landChance(60, "POISON", true, 80, 80, 70, 1, 43, 40,
                45, 300, false, false, 1, (byte) 0), "path", "cubic"));

        System.out.print("{\"pin\":\"ref/acis-382-stable/Formulas.java\",\"generator\":\"tools/acis-debuff-land-oracle/AcisDebuffLandOracle.java\",\"cases\":[");
        for (int i = 0; i < rows.size(); i++) {
            if (i > 0) System.out.print(",");
            printJson(rows.get(i));
        }
        System.out.print("]}");
    }

    static void printJson(Map<String, Object> m) {
        System.out.print("{");
        int i = 0;
        for (var e : m.entrySet()) {
            if (i++ > 0) System.out.print(",");
            System.out.print("\"" + e.getKey() + "\":");
            Object v = e.getValue();
            if (v instanceof Number n) System.out.print(n);
            else System.out.print("\"" + v + "\"");
        }
        System.out.print("}");
    }
}