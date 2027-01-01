import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Random;

/**
 * JSON golden driver for aCis categorized death drops and independent spoil lines.
 * Regenerate: ./scripts/generate_acis_drop_goldens.sh
 */
public final class AcisDropOracle {
    public static void main(String[] args) throws Exception {
        var cases = new ArrayList<Map<String, Object>>();

        cases.add(caseGremlinAdenaSeed42());
        cases.add(caseMultiCategoryNpc20003());
        cases.add(caseSpoilIndependent());
        cases.add(caseDeepBlueGap9());

        var root = new LinkedHashMap<String, Object>();
        root.put("pin", "ref/acis-382-stable/java/L2Attackable-reward/L2Attackable.java");
        root.put("generator", "tools/acis-drop-oracle/AcisDropOracle.java");
        root.put("maxChance", PinnedAcisDropRoller.MAX_CHANCE);
        root.put("cases", cases);
        System.out.print(toJson(root));
    }

    static Map<String, Object> caseGremlinAdenaSeed42() {
        var adena = new PinnedAcisDropRoller.DropLine(57, 7, 13, 1_000_000);
        var cat = new PinnedAcisDropRoller.Category(0, List.of(adena));
        var rnd = new Random(42);
        var stacks = PinnedAcisDropRoller.rollDeath(List.of(cat), rnd, 1, 1, false, PinnedAcisDropRoller.Rates.RETAIL);
        return goldenCase("gremlin_adena_seed_42", stacks);
    }

    static Map<String, Object> caseMultiCategoryNpc20003() {
        var cat0 = new PinnedAcisDropRoller.Category(
                0,
                List.of(new PinnedAcisDropRoller.DropLine(57, 30, 42, 700_000)));
        var cat1 = new PinnedAcisDropRoller.Category(
                1,
                List.of(
                        new PinnedAcisDropRoller.DropLine(112, 1, 1, 79_637),
                        new PinnedAcisDropRoller.DropLine(116, 1, 1, 118_249),
                        new PinnedAcisDropRoller.DropLine(118, 1, 1, 59_125)));
        var rnd = new Random(99001);
        var stacks = PinnedAcisDropRoller.rollDeath(List.of(cat0, cat1), rnd, 5, 5, false, PinnedAcisDropRoller.Rates.RETAIL);
        return goldenCase("multi_category_seed_99001", stacks);
    }

    static Map<String, Object> caseSpoilIndependent() {
        var lines = List.of(
                new PinnedAcisDropRoller.DropLine(1864, 1, 3, 250_000),
                new PinnedAcisDropRoller.DropLine(1865, 1, 1, 150_000));
        var rnd = new Random(7);
        var stacks = PinnedAcisDropRoller.rollSpoil(lines, rnd, 20, 20, false, PinnedAcisDropRoller.Rates.RETAIL);
        return goldenCase("spoil_two_lines_seed_7", stacks);
    }

    static Map<String, Object> caseDeepBlueGap9() {
        var cat = new PinnedAcisDropRoller.Category(
                0, List.of(new PinnedAcisDropRoller.DropLine(57, 1, 1, 1_000_000)));
        var rnd = new Random(1234);
        var stacks = PinnedAcisDropRoller.rollDeath(List.of(cat), rnd, 40, 49, false, PinnedAcisDropRoller.Rates.RETAIL);
        return goldenCase("deep_blue_gap_9_seed_1234", stacks, Map.of("victimLevel", 40, "attackerLevel", 49));
    }

    static Map<String, Object> goldenCase(String id, List<PinnedAcisDropRoller.Stack> stacks) {
        return goldenCase(id, stacks, Map.of());
    }

    static Map<String, Object> goldenCase(String id, List<PinnedAcisDropRoller.Stack> stacks, Map<String, Object> meta) {
        var m = new LinkedHashMap<String, Object>();
        m.put("id", id);
        m.putAll(meta);
        var arr = new ArrayList<Map<String, Object>>();
        for (var s : stacks)
            arr.add(Map.of("itemId", s.itemId, "count", s.count));
        m.put("stacks", arr);
        return m;
    }

    static String toJson(Object o) {
        if (o == null)
            return "null";
        if (o instanceof String s)
            return "\"" + escape(s) + "\"";
        if (o instanceof Number || o instanceof Boolean)
            return o.toString();
        if (o instanceof List<?> list) {
            var sb = new StringBuilder("[");
            boolean first = true;
            for (Object e : list) {
                if (!first)
                    sb.append(',');
                first = false;
                sb.append(toJson(e));
            }
            return sb.append(']').toString();
        }
        if (o instanceof Map<?, ?> map) {
            var sb = new StringBuilder("{");
            boolean first = true;
            for (var e : map.entrySet()) {
                if (!first)
                    sb.append(',');
                first = false;
                sb.append(toJson(String.valueOf(e.getKey()))).append(':').append(toJson(e.getValue()));
            }
            return sb.append('}').toString();
        }
        return toJson(o.toString());
    }

    static String escape(String s) {
        return s.replace("\\", "\\\\").replace("\"", "\\\"");
    }
}