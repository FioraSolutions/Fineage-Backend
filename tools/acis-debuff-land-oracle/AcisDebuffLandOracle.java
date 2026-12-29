import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * JSON golden driver for pinned aCis debuff land-rate ({@link PinnedAcisDebuffLandFormulas} excerpt from
 * ref/acis-382-stable/Formulas.java). Regenerate:
 *   ./scripts/generate_acis_debuff_land_goldens.sh
 */
public final class AcisDebuffLandOracle {
    static double round2(double v) {
        return Math.round(v * 100.0) / 100.0;
    }

    static Map<String, Object> inputs(
            double base,
            String type,
            boolean magic,
            int atk,
            int tgt,
            int ml,
            int lvlDep,
            int con,
            int men,
            double mAtk,
            double mDef,
            boolean bss,
            boolean ignoreResists,
            double vuln,
            byte shld) {
        Map<String, Object> m = new LinkedHashMap<>();
        m.put("baseChance", base);
        m.put("effectType", type);
        m.put("isMagic", magic);
        m.put("attackerLevel", atk);
        m.put("targetLevel", tgt);
        m.put("magicLevel", ml);
        m.put("levelDepend", lvlDep);
        m.put("targetCon", con);
        m.put("targetMen", men);
        m.put("mAtk", mAtk);
        m.put("mDef", mDef);
        m.put("bss", bss);
        m.put("ignoreResists", ignoreResists);
        m.put("vulnMultiplier", vuln);
        m.put("shieldDefense", (int) shld);
        return m;
    }

    static PinnedAcisDebuffLandFormulas.SkillType parseType(String type) {
        if (type == null || type.isBlank())
            return null;
        return PinnedAcisDebuffLandFormulas.SkillType.valueOf(type.trim().toUpperCase());
    }

    static Map<String, Object> skillCase(String name, Object... kv) {
        return caseRow(name, "skill", kv);
    }

    static Map<String, Object> effectCase(String name, Object... kv) {
        return caseRow(name, "effect", kv);
    }

    static Map<String, Object> cubicCase(String name, Object... kv) {
        return caseRow(name, "cubic", kv);
    }

    static Map<String, Object> caseRow(String name, String path, Object... kv) {
        double base = 0;
        String type = "DEBUFF";
        boolean magic = true;
        int atk = 80, tgt = 80, ml = 70, lvlDep = 1, con = 43, men = 40;
        double mAtk = 200, mDef = 200;
        boolean bss = false, ignoreResists = false;
        double vuln = 1;
        byte shld = 0;
        Integer skillId = null;
        String note = null;
        for (int i = 0; i + 1 < kv.length; i += 2) {
            String k = String.valueOf(kv[i]);
            Object v = kv[i + 1];
            switch (k) {
                case "base" -> base = ((Number) v).doubleValue();
                case "type" -> type = (String) v;
                case "magic" -> magic = (Boolean) v;
                case "atk" -> atk = (Integer) v;
                case "tgt" -> tgt = (Integer) v;
                case "ml" -> ml = (Integer) v;
                case "lvlDep" -> lvlDep = (Integer) v;
                case "con" -> con = (Integer) v;
                case "men" -> men = (Integer) v;
                case "mAtk" -> mAtk = ((Number) v).doubleValue();
                case "mDef" -> mDef = ((Number) v).doubleValue();
                case "bss" -> bss = (Boolean) v;
                case "ignoreResists" -> ignoreResists = (Boolean) v;
                case "vuln" -> vuln = ((Number) v).doubleValue();
                case "shld" -> shld = ((Number) byteValue(v)).byteValue();
                case "skillId" -> skillId = (Integer) v;
                case "note" -> note = (String) v;
                default -> throw new IllegalArgumentException(k);
            }
        }
        var st = parseType(type);
        double rate = switch (path) {
            case "effect" -> PinnedAcisDebuffLandFormulas.effectLandRatePercent(
                    base, st, magic, atk, tgt, ml, lvlDep, con, men, mAtk, mDef, bss, vuln, shld);
            case "cubic" -> PinnedAcisDebuffLandFormulas.cubicLandRatePercent(
                    base, st, magic, atk, tgt, ml, lvlDep, con, men, mAtk, mDef, bss, vuln, shld);
            default -> PinnedAcisDebuffLandFormulas.skillLandRatePercent(
                    base, st, magic, atk, tgt, ml, lvlDep, con, men, mAtk, mDef, bss, ignoreResists, vuln, shld);
        };
        Map<String, Object> m = new LinkedHashMap<>();
        m.put("name", name);
        m.put("path", path);
        m.put("expectedChance", round2(rate));
        m.put("inputs", inputs(base, type, magic, atk, tgt, ml, lvlDep, con, men, mAtk, mDef, bss, ignoreResists, vuln, shld));
        if (skillId != null)
            m.put("skillId", skillId);
        if (note != null)
            m.put("note", note);
        return m;
    }

    static long byteValue(Object v) {
        if (v instanceof Number n)
            return n.longValue();
        return Long.parseLong(String.valueOf(v));
    }

    public static void main(String[] args) {
        List<Map<String, Object>> rows = new ArrayList<>();
        rows.add(skillCase("4038_npc_vs_player80_lvl1", "base", 80, "type", "DEBUFF", "atk", 36, "tgt", 80, "ml", 10, "lvlDep", 1,
                "con", 43, "men", 25, "mAtk", 120, "mDef", 400, "skillId", 4038));
        rows.add(skillCase("1206_low_ml_vs80_levelDepend2", "base", 80, "type", "DEBUFF", "atk", 36, "tgt", 80, "ml", 14, "lvlDep", 2,
                "con", 43, "men", 25, "mAtk", 90, "mDef", 400, "skillId", 1206));
        rows.add(effectCase("1290_blizzard_per_effect", "base", 80, "type", "DEBUFF", "atk", 80, "tgt", 80, "ml", 70, "lvlDep", 0,
                "con", 43, "men", 40, "mAtk", 600, "mDef", 350, "skillId", 1290));
        rows.add(skillCase("bss_doubles_inside_sqrt", "base", 80, "bss", true));
        rows.add(skillCase("sps_same_as_none_land_mod", "base", 80));
        rows.add(skillCase("ignore_resists_base_only", "base", 80, "lvlDep", 2, "mAtk", 50, "mDef", 900, "ignoreResists", true, "vuln", 0.5));
        rows.add(skillCase("vuln_poison_resist_70pct", "base", 80, "type", "POISON", "vuln", 0.7));
        rows.add(skillCase("perfect_shield_blocks", "base", 80, "shld", 2));
        rows.add(skillCase("clamp_min_1", "base", 1, "atk", 1, "tgt", 80, "ml", 1, "lvlDep", 2, "mAtk", 10, "mDef", 900, "vuln", 0.01));
        rows.add(skillCase("clamp_max_99", "base", 99, "tgt", 1, "lvlDep", 2, "mAtk", 900, "mDef", 50, "bss", true, "vuln", 2, "men", 20));
        rows.add(skillCase("npc_spirit_mAtk_x2_no_bss", "base", 80, "atk", 36, "tgt", 80, "ml", 10, "lvlDep", 1,
                "con", 43, "men", 25, "mAtk", 240, "mDef", 400, "note", "mAtk already ×2"));
        rows.add(cubicCase("cubic_own_mAtk_not_owner", "base", 60, "type", "POISON", "mAtk", 45, "mDef", 300));

        System.out.print("{\"pin\":\"ref/acis-382-stable/Formulas.java\",\"generator\":\"tools/acis-debuff-land-oracle/AcisDebuffLandOracle.java\",\"slice\":\"tools/acis-debuff-land-oracle/PinnedAcisDebuffLandFormulas.java\",\"cases\":[");
        for (int i = 0; i < rows.size(); i++) {
            if (i > 0)
                System.out.print(",");
            printJson(rows.get(i));
        }
        System.out.print("],\"rollCases\":[");
        appendRollCases();
        System.out.print("]}");
    }

    static void appendRollCases() {
        Object[][] roll = {
                {"zero_chance_never", 0, 0, false},
                {"negative_chance_never", -5, 0, false},
                {"roll0_lands_at_1", 1, 0, true},
                {"roll99_fails_at_99", 99, 99, false},
                {"roll98_lands_at_99", 99, 98, true},
                {"fractional_649_roll6", 6.49, 6, true},
                {"fractional_649_roll7", 6.49, 7, false},
                {"roll49_lands_at_50", 50, 49, true},
                {"roll50_fails_at_50", 50, 50, false},
                {"roll0_lands_fractional", 12.34, 0, true},
        };
        for (int i = 0; i < roll.length; i++) {
            if (i > 0)
                System.out.print(",");
            String name = (String) roll[i][0];
            double rate = ((Number) roll[i][1]).doubleValue();
            int rnd = ((Number) roll[i][2]).intValue();
            boolean expected = (Boolean) roll[i][3];
            boolean actual = PinnedAcisDebuffLandFormulas.rollLand(rnd, rate);
            if (actual != expected)
                throw new IllegalStateException("roll case " + name + " expected " + expected + " got " + actual);
            System.out.print("{\"name\":\"" + name + "\",\"rate\":" + rate + ",\"roll\":" + rnd + ",\"lands\":" + expected + "}");
        }
    }

    static void printJson(Map<String, Object> m) {
        System.out.print(jsonObject(m));
    }

    static String jsonObject(Map<String, Object> m) {
        StringBuilder sb = new StringBuilder("{");
        int i = 0;
        for (var e : m.entrySet()) {
            if (i++ > 0)
                sb.append(",");
            sb.append("\"").append(e.getKey()).append("\":").append(jsonValue(e.getValue()));
        }
        sb.append("}");
        return sb.toString();
    }

    static String jsonValue(Object v) {
        if (v instanceof Map<?, ?> map)
            return jsonObject(cast(map));
        if (v instanceof Boolean b)
            return b.toString();
        if (v instanceof Number n)
            return n.toString();
        return "\"" + v + "\"";
    }

    @SuppressWarnings("unchecked")
    static Map<String, Object> cast(Map<?, ?> map) {
        return (Map<String, Object>) map;
    }
}