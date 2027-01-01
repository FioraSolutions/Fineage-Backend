#!/usr/bin/env python3
"""Exit 0 if any file changed on a PR (origin/BASE...HEAD) matches guard path globs."""

from __future__ import annotations

import fnmatch
import subprocess
import sys

# Mirrors path filters on former per-PR guard workflows (for push, those workflows stay as-is).
GUARD_GLOBS: dict[str, tuple[str, ...]] = {
    "for-tests-hooks": (
        "src/**/*.cs",
        "docs/audit/for-tests-hooks.baseline.txt",
        "docs/audit/for-tests-hooks.md",
        "scripts/check-for-tests-hooks.py",
        ".github/workflows/for-tests-hooks.yml",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
    ),
    "docs-parity-matrix": (
        "docs/mobius-parity-matrix.md",
        "docs/QUEST_STATUS.md",
        "docs/wire-coverage.md",
        "docs/data/retail-net-opcode-map.json",
        "docs/adr/0001-custom-net-wire.md",
        "tools/check_parity_matrix.py",
        "tools/check_retail_opcode_map.py",
        "tools/quest_status.py",
        "data/quest-goldens/**",
        "tests/Fineage.Game.Tests/QuestGoldenScenarioTests.cs",
        "tests/Fineage.Zone.Tests/*.cs",
        ".github/workflows/docs-parity-matrix.yml",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
    ),
    "npc-data-check": (
        "data/npcs.json",
        "data/skill-combat.json",
        "data/npc-ai-support.json",
        "data/skills.json",
        "data/item-skills.json",
        "tools/import_skill_combat.py",
        "tools/mobius_pin.py",
        "scripts/sync_skill_defs_from_mobius.py",
        "scripts/sync_debuff_land_meta_from_mobius.py",
        "scripts/sync_acis_debuff_land_meta.py",
        "scripts/sync_acis_skill_reflect_meta.py",
        "scripts/sync_acis_cubic_land_meta.py",
        "scripts/sync_acis_skill_stat_funcs.py",
        "scripts/skill_stat_func_core.py",
        "data/skill-passives.json",
        "data/cubics.json",
        "ref/acis-382-stable/**",
        "tools/acis-debuff-land-oracle/**",
        "tools/acis-magic-oracle/**",
        "scripts/sync_acis_debuff_land_oracle_from_pin.py",
        "scripts/generate_acis_debuff_land_goldens.sh",
        "scripts/generate_acis_magic_goldens.sh",
        "data/acis-debuff-land-goldens.json",
        "data/acis-magic-goldens.json",
        "ref/acis-interlude-c6-pin.json",
        "data/debuff-land-rate-guaranteed.json",
        "data/debuff-land-rate-acis-audit.json",
        "data/acis-effect-zone-debuff-skills.json",
        "scripts/sync_acis_effect_zone_skills.py",
        "docs/data/skill-combat-ct0.md",
        "tools/import_npc_templates.py",
        "tools/regen_npcs.py",
        "tools/check_npc_guards.py",
        "scripts/gen_npc_*.py",
        "docs/npc-data-overrides.md",
        ".github/workflows/npc-data-check.yml",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
    ),
    "item-data-check": (
        "data/items.json",
        "data/buylists.json",
        "data/item-stat-client-authority.json",
        "data/buylist-gm-additions.json",
        "data/html/admin/**",
        "tools/import_item_stats.py",
        "tools/import_buylist_prices.py",
        "tools/check_gm_shop_lists.py",
        "tools/mobius_pin.py",
        "docs/item-data-overrides.md",
        ".github/workflows/item-data-check.yml",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
    ),
    "quest-data-check": (
        "data/quests/00255_tutorial/**",
        "data/quests/00999_t0_tutorial/**",
        "data/quests/00256_newbie_helper/**",
        "data/mobius-quest-dialogs/scripts/quests/Q00255_Tutorial/**",
        "data/mobius-quest-dialogs/scripts/quests/Q00999_T0Tutorial/**",
        "scripts/gen_t0_tutorial.py",
        "scripts/questio.py",
        ".github/workflows/quest-data-check.yml",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
    ),
    "acis-regen-check": (
        "src/Fineage.Zone/Combat/ZoneRegen.cs",
        "src/Fineage.Zone/World/ZoneWorldRegen*.cs",
        "tools/Fineage.QaBots/Oracle/PinnedAcisRegenFormulas.cs",
        "scripts/check_acis_regen_formulas.py",
        "tests/Fineage.Zone.Tests/ZoneRegenTests.cs",
        "tests/Fineage.Zone.Tests/ZoneRecoveryAndCpRegenTests.cs",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
        "scripts/ci-pr-paths-touch.py",
    ),
    "zone-types-check": (
        "data/zone-types.json",
        "ref/acis-382-stable/data/xml/zones/BossZone.xml",
        "ref/acis-382-stable/data/xml/zones/EffectZone.xml",
        "ref/acis-382-stable/data/xml/zones/TownZone.xml",
        "tools/import_acis_zones.py",
        "tools/import_boss_zones_acis.py",
        "tools/import_zone_types.py",
        "tests/Fineage.Zone.Tests/ZoneInterludeC6ZoneDataTests.cs",
        ".github/workflows/zone-types-check.yml",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
    ),
    "geodata-regions-check": (
        "data/geodata-regions.json",
        "data/spawns/**",
        "data/raidbosses.json",
        "data/map-regions.json",
        "data/water-zones.json",
        "scripts/gen-geodata-regions.py",
        "tests/Fineage.Zone.Tests/GeodataRegionsCoverageTests.cs",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
        "scripts/ci-pr-paths-touch.py",
    ),
    "teleports-check": (
        "data/teleports.json",
        "data/html/teleporter/**",
        "ref/acis-382-stable/data/xml/teleportLocations.xml",
        "tools/import_acis_teleports.py",
        "tests/Fineage.QaBots.Tests/GatekeeperRoutesTests.cs",
        "tests/Fineage.Game.Tests/AcisTeleportsImportTests.cs",
        ".github/workflows/teleports-check.yml",
        ".github/workflows/pr-guards.yml",
        "scripts/ci-pr-guards.sh",
        "scripts/ci-pr-paths-touch.py",
    ),
}


def _matches(path: str, pattern: str) -> bool:
    if "**" in pattern:
        # fnmatch does not treat **; normalize common cases
        if pattern.endswith("/**"):
            prefix = pattern[: -len("/**")]
            return path == prefix or path.startswith(prefix + "/")
        if pattern.endswith("**"):
            prefix = pattern[: -len("**")]
            return path.startswith(prefix)
    if "*" in pattern or "?" in pattern:
        return fnmatch.fnmatch(path, pattern)
    return path == pattern


def changed_files(base_ref: str) -> list[str]:
    rev = f"origin/{base_ref}...HEAD"
    out = subprocess.check_output(
        ["git", "diff", "--name-only", rev],
        text=True,
        stderr=subprocess.STDOUT,
    )
    return [line for line in out.splitlines() if line.strip()]


def guard_touches(guard: str, base_ref: str) -> bool:
    patterns = GUARD_GLOBS.get(guard)
    if not patterns:
        raise SystemExit(f"unknown guard: {guard}")
    files = changed_files(base_ref)
    for path in files:
        for pat in patterns:
            if _matches(path, pat):
                return True
    return False


def main() -> None:
    if len(sys.argv) != 3:
        raise SystemExit("usage: ci-pr-paths-touch.py <guard> <base_ref>")
    guard, base_ref = sys.argv[1], sys.argv[2]
    raise SystemExit(0 if guard_touches(guard, base_ref) else 1)


if __name__ == "__main__":
    main()