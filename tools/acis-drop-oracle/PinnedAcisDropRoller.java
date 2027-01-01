// Pinned excerpt from ref/acis-382-stable/java/L2Attackable-reward/L2Attackable.java (drop/spoil reward rolling).

import java.util.ArrayList;
import java.util.List;
import java.util.Random;

public final class PinnedAcisDropRoller {
    static final int MAX_CHANCE = 1_000_000;
    static final int ADENA = 57;

    static final class DropLine {
        final int itemId, min, max;
        final long chance;

        DropLine(int itemId, int min, int max, long chance) {
            this.itemId = itemId;
            this.min = min;
            this.max = max;
            this.chance = chance;
        }
    }

    static final class Category {
        final int id;
        final List<DropLine> drops;

        Category(int id, List<DropLine> drops) {
            this.id = id;
            this.drops = drops;
        }

        long categoryChance() {
            long s = 0;
            for (DropLine d : drops)
                s += Math.max(0, d.chance);
            return s;
        }
    }

    public static final class Rates {
        final double deathChance;
        final double deathAmount;
        final double spoilChance;
        final double spoilAmount;
        final double adenaAmount;

        public Rates(double deathChance, double deathAmount, double spoilChance, double spoilAmount, double adenaAmount) {
            this.deathChance = deathChance;
            this.deathAmount = deathAmount;
            this.spoilChance = spoilChance;
            this.spoilAmount = spoilAmount;
            this.adenaAmount = adenaAmount;
        }

        static final Rates RETAIL = new Rates(1, 1, 1, 1, 1);
    }

    public static final class Stack {
        public final int itemId;
        public final int count;

        Stack(int itemId, int count) {
            this.itemId = itemId;
            this.count = count;
        }
    }

    static int calculateLevelModifierForDrop(int victimLevel, int attackerLevel) {
        if (attackerLevel - 9 < victimLevel)
            return 0;
        return (attackerLevel - (victimLevel + 8)) * 9;
    }

    public static List<Stack> rollDeath(List<Category> categories, Random rnd, int victimLevel, int attackerLevel, boolean raid, Rates rates) {
        int levelModifier = calculateLevelModifierForDrop(victimLevel, attackerLevel);
        List<Stack> out = new ArrayList<>();
        for (Category cat : categories) {
            if (cat.id == -1)
                continue;
            Stack s = calculateCategorized(cat, rnd, levelModifier, raid, rates);
            if (s != null)
                out.add(s);
        }
        return out;
    }

    public static List<Stack> rollSpoil(List<DropLine> lines, Random rnd, int victimLevel, int attackerLevel, boolean raid, Rates rates) {
        int levelModifier = calculateLevelModifierForDrop(victimLevel, attackerLevel);
        List<Stack> out = new ArrayList<>();
        for (DropLine line : lines) {
            Stack s = calculateReward(line, rnd, levelModifier, true, raid, rates);
            if (s != null)
                out.add(s);
        }
        return out;
    }

    static Stack calculateCategorized(Category category, Random rnd, int levelModifier, boolean raid, Rates rates) {
        long base = category.categoryChance();
        if (base <= 0)
            return null;
        double categoryDropChance = base;
        if (levelModifier > 0) {
            int deepBlueDrop = 3;
            categoryDropChance = (categoryDropChance - (categoryDropChance * levelModifier / 100.0)) / deepBlueDrop;
        }
        categoryDropChance *= rates.deathChance;
        if (categoryDropChance < 1)
            categoryDropChance = 1;
        if (rnd.nextInt(MAX_CHANCE) >= categoryDropChance)
            return null;
        DropLine drop = pickWeighted(category.drops, rnd);
        if (drop == null)
            return null;
        double dropChance = drop.chance;
        boolean adena = drop.itemId == ADENA;
        if (adena)
            dropChance *= rates.deathChance;
        else
            dropChance *= rates.deathChance;
        if (dropChance < MAX_CHANCE)
            dropChance = MAX_CHANCE;
        int count = rollQuantity(drop, dropChance, rnd, rates, adena);
        return count > 0 ? new Stack(drop.itemId, count) : null;
    }

    static Stack calculateReward(DropLine drop, Random rnd, int levelModifier, boolean isSweep, boolean raid, Rates rates) {
        double dropChance = drop.chance;
        if (levelModifier > 0) {
            int deepBlueDrop = 3;
            if (drop.itemId == ADENA) {
                int itemRate = (int) Math.max(1, Math.floor(rates.deathChance));
                deepBlueDrop *= itemRate;
            }
            dropChance = (dropChance - (dropChance * levelModifier / 100.0)) / deepBlueDrop;
        }
        if (drop.itemId == ADENA)
            dropChance *= rates.deathChance;
        else if (isSweep)
            dropChance *= rates.spoilChance;
        else
            dropChance *= rates.deathChance;
        if (dropChance < 1)
            dropChance = 1;
        if (rnd.nextInt(MAX_CHANCE) >= dropChance)
            return null;
        int count = rollQuantity(drop, dropChance, rnd, rates, drop.itemId == ADENA);
        return count > 0 ? new Stack(drop.itemId, count) : null;
    }

    static int rollQuantity(DropLine drop, double dropChance, Random rnd, Rates rates, boolean adena) {
        int itemCount = 0;
        double chance = dropChance;
        int random = rnd.nextInt(MAX_CHANCE);
        while (random < chance) {
            itemCount += rollCount(drop.min, drop.max, amountMul(rates, adena), rnd);
            chance -= MAX_CHANCE;
        }
        return itemCount;
    }

    static double amountMul(Rates rates, boolean adena) {
        double m = rates.deathAmount;
        if (adena && rates.adenaAmount > 0)
            m *= rates.adenaAmount;
        return m;
    }

    static int rollCount(int min, int max, double amountMul, Random rnd) {
        if (max < min) {
            int t = min;
            min = max;
            max = t;
        }
        int base = min == max ? min : rnd.nextInt(max - min + 1) + min;
        if (amountMul <= 0)
            return 0;
        int scaled = (int) Math.floor(base * amountMul);
        return Math.max(scaled, base > 0 ? 1 : 0);
    }

    static DropLine pickWeighted(List<DropLine> drops, Random rnd) {
        long sum = 0;
        for (DropLine d : drops)
            sum += Math.max(0, d.chance);
        if (sum <= 0)
            return null;
        if (sum > Integer.MAX_VALUE)
            throw new IllegalStateException("category weight sum too large");
        int pick = rnd.nextInt((int) sum);
        for (DropLine d : drops) {
            int w = (int) Math.max(0, d.chance);
            pick -= w;
            if (pick < 0)
                return d;
        }
        return drops.get(drops.size() - 1);
    }
}