#!/usr/bin/env bash
# Run one shard of Fineage.Zone.Tests with a shared filter prefix + per-class FQCN clauses.
set -euo pipefail

SHARD="${1:?shard index 0..N-1}"
SHARD_COUNT="${2:?shard count}"
TEST_FILTER_PREFIX="${3:?filter prefix e.g. Category=Integration or Category!=Slow&...}"
GROUP="${4:?artifact group label e.g. zone-fast-unit-shard}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${5:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"
CONFIGURATION="${CONFIGURATION:-Release}"

# shellcheck source=scripts/ci-zone-shard-common.sh
source "${ROOT}/scripts/ci-zone-shard-common.sh"

cd "$ROOT"

if ! [[ "$SHARD" =~ ^[0-9]+$ ]] || ! [[ "$SHARD_COUNT" =~ ^[0-9]+$ ]]; then
  echo "shard arguments must be non-negative integers" >&2
  exit 1
fi
if (( SHARD >= SHARD_COUNT )); then
  echo "shard index $SHARD must be < shard count $SHARD_COUNT" >&2
  exit 1
fi

mapfile -t CLASSES < <(zone_list_unique_test_classes "$PROJECT" "$CONFIGURATION" "$TEST_FILTER_PREFIX")

SHARD_CLASSES=()
while IFS= read -r cls; do
  [[ -n "$cls" ]] && SHARD_CLASSES+=("$cls")
done < <(zone_assign_classes_to_shard "$SHARD" "$SHARD_COUNT" "${CLASSES[@]}")

if ((${#SHARD_CLASSES[@]} == 0)); then
  echo "shard $SHARD/$SHARD_COUNT: no test classes assigned (unexpected)" >&2
  exit 1
fi

FILTER="$(zone_build_combined_filter "$TEST_FILTER_PREFIX" "${CLASSES[@]}" -- "${SHARD_CLASSES[@]}")"

echo "shard $SHARD/$SHARD_COUNT: ${#SHARD_CLASSES[@]} classes, filter length ${#FILTER}"

RESULTS_DIR="${ROOT}/local-logs/${GROUP}-${SHARD}"
mkdir -p "$RESULTS_DIR"
printf '%s\n' "${SHARD_CLASSES[@]}" >"${RESULTS_DIR}/assigned-classes.txt"

TRX="${RESULTS_DIR}/${GROUP}-${SHARD}.trx"
LOG="${RESULTS_DIR}/dotnet-test.log"

set +e
dotnet test "$PROJECT" \
  --configuration "$CONFIGURATION" \
  --no-build \
  --filter "$FILTER" \
  --results-directory "$RESULTS_DIR" \
  --logger "trx;LogFileName=$(basename "$TRX")" \
  --verbosity minimal \
  --blame-hang \
  --blame-hang-timeout 15m \
  --blame-hang-dump-type none \
  2>&1 | tee "$LOG"
TEST_EXIT=$?
set -e

fail_shard() {
  echo "shard $SHARD/$SHARD_COUNT FAIL: $*" >&2
  exit 1
}

if grep -q 'Exception filtering tests' "$LOG"; then
  fail_shard "TestCaseFilter is invalid (see dotnet-test.log)"
fi
if grep -q 'No test matches the given testcase filter' "$LOG"; then
  fail_shard "filter matched zero tests — broken shard filter"
fi

EXECUTED="$(zone_trx_counter "$TRX" executed)"
SKIPPED="$(zone_trx_counter "$TRX" skipped)"
if [[ -z "$EXECUTED" || "$EXECUTED" == "0" ]]; then
  fail_shard "TRX reports executed=${EXECUTED:-missing} (filter must not silently run nothing)"
fi

echo "shard $SHARD/$SHARD_COUNT: executed=$EXECUTED skipped=${SKIPPED:-0} (trx: $TRX, dotnet exit $TEST_EXIT)"

if (( TEST_EXIT != 0 )); then
  exit "$TEST_EXIT"
fi