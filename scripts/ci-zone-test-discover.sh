#!/usr/bin/env bash
# Discover Fineage.Zone.Tests for a filter; write count + per-shard class layout (no frozen baseline).
set -euo pipefail

GROUP="${1:?group label e.g. zone-fast-unit or zone-integration}"
TEST_FILTER="${2:?dotnet test filter}"
SHARD_COUNT="${3:?shard count for layout artifact}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${4:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"
CONFIGURATION="${CONFIGURATION:-Release}"
OUTPUT_DIR="${5:-${ROOT}/local-logs/${GROUP}-discover}"

# shellcheck source=scripts/ci-zone-shard-common.sh
source "${ROOT}/scripts/ci-zone-shard-common.sh"

cd "$ROOT"

if ! [[ "$SHARD_COUNT" =~ ^[0-9]+$ ]] || (( SHARD_COUNT < 1 )); then
  echo "shard count must be a positive integer" >&2
  exit 1
fi

dotnet build "$PROJECT" --configuration "$CONFIGURATION" --verbosity minimal

mapfile -t CLASSES < <(zone_list_unique_test_classes "$PROJECT" "$CONFIGURATION" "$TEST_FILTER")

mapfile -t DISCOVERED < <(
  dotnet test "$PROJECT" \
    --configuration "$CONFIGURATION" \
    --no-build \
    --list-tests \
    --filter "$TEST_FILTER" \
    --verbosity quiet \
    | sed -n 's/^ *//p' \
    | grep -E '^Fineage\.'
)

DISCOVERED_COUNT="${#DISCOVERED[@]}"
mkdir -p "$OUTPUT_DIR"
printf '%s\n' "$DISCOVERED_COUNT" >"${OUTPUT_DIR}/discovered-count.txt"
printf '%s\n' "$TEST_FILTER" >"${OUTPUT_DIR}/test-filter.txt"
printf '%s\n' "$GROUP" >"${OUTPUT_DIR}/group.txt"

{
  printf 'shard\tclasses\n'
  for ((shard = 0; shard < SHARD_COUNT; shard++)); do
    count=0
    for cls in "${CLASSES[@]}"; do
      hash="$(printf '%s' "$cls" | cksum | awk '{print $1}')"
      if (( hash % SHARD_COUNT == shard )); then
        ((count++)) || true
      fi
    done
    printf '%s\t%s\n' "$shard" "$count"
  done
} >"${OUTPUT_DIR}/shard-class-counts.tsv"

{
  printf 'shard\tclass\n'
  for ((shard = 0; shard < SHARD_COUNT; shard++)); do
    for cls in "${CLASSES[@]}"; do
      hash="$(printf '%s' "$cls" | cksum | awk '{print $1}')"
      if (( hash % SHARD_COUNT == shard )); then
        printf '%s\t%s\n' "$shard" "$cls"
      fi
    done
  done
} >"${OUTPUT_DIR}/shard-class-assignments.tsv"

chmod +x "${ROOT}/scripts/ci-zone-integration-validate-shards.sh"
SHARD_TEST_COUNTS="${OUTPUT_DIR}/shard-test-counts.tsv"
printf 'shard\ttests_discovered\n' >"$SHARD_TEST_COUNTS"
for ((shard = 0; shard < SHARD_COUNT; shard++)); do
  mapfile -t SHARD_CLASSES_ROW < <(zone_assign_classes_to_shard "$shard" "$SHARD_COUNT" "${CLASSES[@]}")
  shard_filter="$(zone_build_combined_filter "$TEST_FILTER" "${CLASSES[@]}" -- "${SHARD_CLASSES_ROW[@]}")"
  shard_count="$(
    dotnet test "$PROJECT" \
      --configuration "$CONFIGURATION" \
      --no-build \
      --list-tests \
      --filter "$shard_filter" \
      --verbosity quiet \
      | sed -n 's/^ *//p' \
      | grep -cE '^Fineage\.' || true
  )"
  printf '%s\t%s\n' "$shard" "$shard_count" >>"$SHARD_TEST_COUNTS"
done
"${ROOT}/scripts/ci-zone-integration-validate-shards.sh" "$PROJECT" "$SHARD_COUNT" "$TEST_FILTER"

echo "${GROUP} discover: ${DISCOVERED_COUNT} tests, ${#CLASSES[@]} classes (filter length ${#TEST_FILTER})"
echo "${GROUP} discover artifacts: ${OUTPUT_DIR}"