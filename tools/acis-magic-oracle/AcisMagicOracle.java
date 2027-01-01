import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * JSON golden driver for aCis magic success / mcrit / calcMagicDam failure branch.
 * Regenerate: ./scripts/generate_acis_magic_goldens.sh
 */
public final class AcisMagicOracle {
    static Map<String, Object> caseRow(String name, Object... kv) {
        int target = 40, attacker = 40, ml = 40, lvlDep = 0;
        boolean weaponPenalty = false;
        int mRate = 10, critRoll = 500, successRoll = 0, secondRoll = 0;
        boolean casterPlayer = true;
        boolean npcMcrit = false;
        double mAtk = 100, mDef = 50, power = 20;
        for (int i = 0; i + 1 < kv.length; i += 2) {
            String k = (String) kv[i];
            Object v = kv[i + 1];
            switch (k) {
                case "target" -> target = (Integer) v;
                case "attacker" -> attacker = (Integer) v;
                case "ml" -> ml = (Integer) v;
                case "lvlDep" -> lvlDep = (Integer) v;
                case "weaponPenalty" -> weaponPenalty = (Boolean) v;
                case "mRate" -> mRate = (Integer) v;
                case "critRoll" -> critRoll = (Integer) v;
                case "successRoll" -> successRoll = (Integer) v;
                case "secondRoll" -> secondRoll = (Integer) v;
                case "casterPlayer" -> casterPlayer = (Boolean) v;
                case "mAtk" -> mAtk = ((Number) v).doubleValue();
                case "mDef" -> mDef = ((Number) v).doubleValue();
                case "power" -> power = ((Number) v).doubleValue();
                default -> throw new IllegalArgumentException(k);
            }
        }
        int failRate =
                PinnedAcisMagicFormulas.calcMagicFailRatePermyriad(
                        target, attacker, ml, lvlDep, weaponPenalty);
        boolean mcrit = PinnedAcisMagicFormulas.calcMCrit(mRate, critRoll);
        PinnedAcisMagicFormulas.MagicOutcome outcome =
                PinnedAcisMagicFormulas.resolveOutcome(
                        casterPlayer,
                        target,
                        attacker,
                        ml,
                        lvlDep,
                        weaponPenalty,
                        mcrit,
                        successRoll,
                        secondRoll);
        double base = PinnedAcisMagicFormulas.calcMagicDamCore(mAtk, mDef, power);
        int damage = PinnedAcisMagicFormulas.damageAfterOutcome(base, outcome);

        Map<String, Object> inputs = new LinkedHashMap<>();
        inputs.put("targetLevel", target);
        inputs.put("attackerLevel", attacker);
        inputs.put("skillMagicLevel", ml);
        inputs.put("levelDepend", lvlDep);
        inputs.put("expertiseWeaponPenalty", weaponPenalty);
        inputs.put("mCritRatePermille", mRate);
        inputs.put("critRoll", critRoll);
        inputs.put("successRoll", successRoll);
        inputs.put("secondSuccessRoll", secondRoll);
        inputs.put("casterIsPlayer", casterPlayer);
        inputs.put("mAtk", mAtk);
        inputs.put("mDef", mDef);
        inputs.put("power", power);

        Map<String, Object> row = new LinkedHashMap<>();
        row.put("name", name);
        row.put("failRatePermyriad", failRate);
        row.put("mcrit", mcrit);
        row.put("outcome", outcome.name());
        row.put("damage", damage);
        row.put("inputs", inputs);
        return row;
    }

    public static void main(String[] args) {
        List<Object> cases = new ArrayList<>();
        cases.add(caseRow("same_level_low_fail_rate", "target", 40, "attacker", 40, "ml", 40, "successRoll", 200));
        cases.add(
                caseRow(
                        "ten_level_gap_fail_rate",
                        "target",
                        50,
                        "attacker",
                        40,
                        "ml",
                        40,
                        "successRoll",
                        500));
        cases.add(
                caseRow(
                        "expertise_weapon_penalty_floor",
                        "target",
                        40,
                        "attacker",
                        40,
                        "ml",
                        40,
                        "weaponPenalty",
                        true,
                        "successRoll",
                        9900));
        cases.add(
                caseRow(
                        "crit_x4",
                        "mRate",
                        50,
                        "critRoll",
                        10,
                        "successRoll",
                        5000));
        cases.add(
                caseRow(
                        "uncapped_mcrit_500",
                        "mRate",
                        500,
                        "critRoll",
                        400,
                        "successRoll",
                        5000));
        cases.add(
                caseRow(
                        "half_fail_player",
                        "successRoll",
                        50,
                        "secondRoll",
                        5000));
        cases.add(
                caseRow(
                        "resisted_level_gap",
                        "target",
                        55,
                        "attacker",
                        40,
                        "ml",
                        40,
                        "successRoll",
                        50,
                        "secondRoll",
                        50));
        cases.add(
                caseRow(
                        "npc_fail_keeps_damage_no_crit",
                        "casterPlayer",
                        false,
                        "successRoll",
                        50,
                        "mRate",
                        500,
                        "critRoll",
                        0));

        Map<String, Object> root = new LinkedHashMap<>();
        root.put("pin", "ref/acis-382-stable/Formulas.java");
        root.put("generator", "tools/acis-magic-oracle/AcisMagicOracle.java");
        root.put("cases", cases);
        System.out.println(toJson(root));
    }

    static String toJson(Object o) {
        if (o == null) return "null";
        if (o instanceof String s) return "\"" + s.replace("\\", "\\\\").replace("\"", "\\\"") + "\"";
        if (o instanceof Number || o instanceof Boolean) return o.toString();
        if (o instanceof Map<?, ?> map) {
            StringBuilder sb = new StringBuilder("{");
            boolean first = true;
            for (var e : map.entrySet()) {
                if (!first) sb.append(',');
                first = false;
                sb.append(toJson(e.getKey().toString())).append(':').append(toJson(e.getValue()));
            }
            return sb.append('}').toString();
        }
        if (o instanceof List<?> list) {
            StringBuilder sb = new StringBuilder("[");
            boolean first = true;
            for (Object item : list) {
                if (!first) sb.append(',');
                first = false;
                sb.append(toJson(item));
            }
            return sb.append(']').toString();
        }
        throw new IllegalArgumentException(o.getClass().getName());
    }
}