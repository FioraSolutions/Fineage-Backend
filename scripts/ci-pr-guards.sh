#!/usr/bin/env bash
# Consolidated PR guards (single runner): monitoring, optional data/docs paths, dev load-test skip notice.
set -euo pipefail

BASE_REF="${BASE_REF:?BASE_REF required}"
EVENT_NAME="${GITHUB_EVENT_NAME:-pull_request}"
PR_LABELS="${PR_LABELS:-}"

paths_touch() {
  python3 scripts/ci-pr-paths-touch.py "$1" "$BASE_REF"
}

skip_guard() {
  echo "Skipping $1 (no paths touched on this PR)."
}

run_monitoring_rules() {
  echo "=== monitoring-rules ==="
  local version sha archive dir
  version="${PROMETHEUS_VERSION:?}"
  sha="${PROMETHEUS_SHA256:?}"
  archive="prometheus-${version}.linux-amd64.tar.gz"
  scripts/ci-retry.sh curl -fsSL -o "$RUNNER_TEMP/$archive" \
    "https://github.com/prometheus/prometheus/releases/download/v${version}/${archive}"
  echo "${sha}  $RUNNER_TEMP/$archive" | sha256sum -c -
  tar -xzf "$RUNNER_TEMP/$archive" -C "$RUNNER_TEMP"
  dir="$RUNNER_TEMP/prometheus-${version}.linux-amd64"
  export PATH="$dir:$PATH"
  (
    cd monitoring/prometheus
    promtool check config prometheus.yml
    promtool check rules rules/*.yml
    promtool test rules tests/*.test.yml
  )
  for f in monitoring/grafana/dashboards/*.json; do
    python3 -m json.tool "$f" >/dev/null
    echo "ok $f"
  done
}

run_load_test_skip_notice() {
  if [[ "$EVENT_NAME" != pull_request ]]; then
    return 0
  fi
  if [[ "$BASE_REF" == "dev" ]]; then
    if [[ "$PR_LABELS" == *perf* ]]; then
      echo "Load-test smoke runs via build-and-test (perf label)."
    else
      echo "Load-test smoke skipped (ordinary dev PR fast gate)."
    fi
  fi
}

run_for_tests_hooks() {
  echo "=== for-tests-hooks ==="
  python3 scripts/check-for-tests-hooks.py --check
  python3 scripts/check-for-tests-hooks.py --write-doc
  git diff --exit-code docs/audit/for-tests-hooks.md
}

run_docs_parity_matrix() {
  echo "=== docs-parity-matrix ==="
  python3 tools/check_parity_matrix.py
  python3 tools/check_retail_opcode_map.py
  python3 tools/quest_status.py --check
}

fetch_mobius_npc_sparse() {
  local pin mob_dir
  pin="$(python3 -c "import re;print(re.search(r'PINNED_MOBIUS_COMMIT\s*=\s*\"([0-9a-f]{40})\"', open('tools/import_npc_templates.py').read()).group(1))")"
  mob_dir="$RUNNER_TEMP/mobius"
  mkdir -p "$mob_dir" && cd "$mob_dir"
  git init -q
  git remote add origin https://gitlab.com/MobiusDevelopment/L2J_Mobius.git
  git sparse-checkout set --no-cone /L2J_Mobius_CT_0_Interlude/dist/game/data/stats/npcs/ /L2J_Mobius_CT_0_Interlude/dist/game/data/stats/skills/ /L2J_Mobius_CT_0_Interlude/dist/game/data/scripts/ai/
  git fetch -q --depth 1 --filter=blob:none origin "$pin"
  git checkout -q FETCH_HEAD
  test "$(git rev-parse HEAD)" = "$pin"
  cd - >/dev/null
  echo "$mob_dir"
}

run_npc_data_check() {
  echo "=== npc-data-check ==="
  local mob_root mob
  mob_root="$(fetch_mobius_npc_sparse)"
  mob="$mob_root/L2J_Mobius_CT_0_Interlude"
  python3 tools/import_npc_templates.py "$mob" --check
  python3 tools/import_skill_combat.py "$mob"
  mob_skills="$mob/dist/game/data/stats/skills"
  python3 scripts/sync_skill_defs_from_mobius.py --self-test
  python3 scripts/sync_skill_defs_from_mobius.py --cast-times --check --mobius "$mob_skills"
  python3 scripts/sync_debuff_land_meta_from_mobius.py --self-test
  python3 scripts/sync_debuff_land_meta_from_mobius.py --check "$mob_skills"
  python3 scripts/sync_debuff_land_meta_from_mobius.py --verify-idempotent "$mob_skills"
  python3 scripts/sync_acis_debuff_land_meta.py --check
  python3 scripts/sync_acis_skill_reflect_meta.py --check
  python3 scripts/sync_acis_effect_zone_skills.py --check
  python3 scripts/sync_acis_cubic_land_meta.py --check
  python3 scripts/sync_acis_skill_stat_funcs.py --check
  python3 scripts/sync_acis_skill_stat_funcs.py --check --include-stat-effects
  python3 scripts/sync_acis_skill_stat_funcs.py --check --include-pvp-damage
  python3 scripts/check_acis_stat_func_order.py
  python3 scripts/check_acis_skill_cast_gates_pr_a.py
  python3 scripts/check_acis_skill_cast_gates_pr_b.py
  python3 scripts/sync_acis_debuff_land_oracle_from_pin.py --check
  ./scripts/generate_acis_debuff_land_goldens.sh
  git diff --exit-code data/acis-debuff-land-goldens.json
  ./scripts/generate_acis_magic_goldens.sh
  git diff --exit-code data/acis-magic-goldens.json
  ./scripts/generate_acis_drop_goldens.sh
  git diff --exit-code data/acis-drop-goldens.json
  python3 scripts/gen_drops_acis.py --check
  python3 scripts/gen_npc_ai_support.py "$mob" --check
  python3 tools/check_npc_guards.py "$mob" --self-test
  python3 scripts/gen_npc_beast_shot_counts.py --self-test
  python3 tools/import_summon_beast_shots.py --self-test
  python3 tools/regen_npcs.py "$mob"
  git diff --stat --exit-code data/npcs.json
  python3 scripts/sync_npc_templates_from_acis.py --check
  python3 scripts/gen_acis_npc_import_goldens.py
  git diff --exit-code data/acis-npc-import-goldens.json
  python3 scripts/gen_npc_lethalable.py "$mob/dist/game/data" --check
}

fetch_mobius_items_sparse() {
  local pin mob_dir
  pin="$(python3 -c "import re;print(re.search(r'PINNED_MOBIUS_COMMIT\s*=\s*\"([0-9a-f]{40})\"', open('tools/import_npc_templates.py').read()).group(1))")"
  mob_dir="$RUNNER_TEMP/mobius-items"
  mkdir -p "$mob_dir" && cd "$mob_dir"
  git init -q
  git remote add origin https://gitlab.com/MobiusDevelopment/L2J_Mobius.git
  git sparse-checkout set --no-cone /L2J_Mobius_CT_0_Interlude/dist/game/data/stats/items/ /L2J_Mobius_CT_0_Interlude/dist/game/data/buylists/
  git fetch -q --depth 1 --filter=blob:none origin "$pin"
  git checkout -q FETCH_HEAD
  test "$(git rev-parse HEAD)" = "$pin"
  cd - >/dev/null
  echo "$mob_dir"
}

run_item_data_check() {
  echo "=== item-data-check ==="
  local mob_root mob
  mob_root="$(fetch_mobius_items_sparse)"
  mob="$mob_root/L2J_Mobius_CT_0_Interlude"
  python3 tools/import_item_stats.py "$mob"
  python3 tools/import_buylist_prices.py "$mob"
  python3 tools/check_gm_shop_lists.py
}

run_quest_data_check() {
  echo "=== quest-data-check ==="
  python3 scripts/gen_t0_tutorial.py --check
  python3 scripts/gen_t0_tutorial.py
  git diff --stat --exit-code data/quests
}

run_acis_regen_check() {
  echo "=== acis-regen-check ==="
  python3 scripts/check_acis_regen_formulas.py
}

run_zone_types_check() {
  echo "=== zone-types-check (boss-zone-acis-pin) ==="
  python3 tools/import_acis_zones.py --check
}

run_teleports_check() {
  echo "=== teleports-check (gatekeeper-acis-pin) ==="
  python3 tools/import_acis_teleports.py --check
}

run_geodata_regions_check() {
  echo "=== geodata-regions-check ==="
  python3 scripts/gen-geodata-regions.py --check
}

cd "$(git rev-parse --show-toplevel)"
git fetch origin "$BASE_REF" --depth=1 2>/dev/null || true

run_monitoring_rules
run_load_test_skip_notice

if paths_touch for-tests-hooks; then run_for_tests_hooks; else skip_guard for-tests-hooks; fi
if paths_touch docs-parity-matrix; then run_docs_parity_matrix; else skip_guard docs-parity-matrix; fi
if paths_touch npc-data-check; then run_npc_data_check; else skip_guard npc-data-check; fi
if paths_touch item-data-check; then run_item_data_check; else skip_guard item-data-check; fi
if paths_touch quest-data-check; then run_quest_data_check; else skip_guard quest-data-check; fi
if paths_touch acis-regen-check; then run_acis_regen_check; else skip_guard acis-regen-check; fi
if paths_touch zone-types-check; then run_zone_types_check; else skip_guard zone-types-check; fi
if paths_touch teleports-check; then run_teleports_check; else skip_guard teleports-check; fi
if paths_touch geodata-regions-check; then run_geodata_regions_check; else skip_guard geodata-regions-check; fi

echo "pr-guards finished OK."