#!/usr/bin/env bash
# Run one shard of Fineage.Zone.Tests Category=Integration (parallel CI).
set -euo pipefail

SHARD="${1:?shard index 0..N-1}"
SHARD_COUNT="${2:?shard count}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${3:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"
CONFIGURATION="${CONFIGURATION:-Release}"

cd "$ROOT"

if ! [[ "$SHARD" =~ ^[0-9]+$ ]] || ! [[ "$SHARD_COUNT" =~ ^[0-9]+$ ]]; then
  echo "shard arguments must be non-negative integers" >&2
  exit 1
fi
if (( SHARD >= SHARD_COUNT )); then
  echo "shard index $SHARD must be < shard count $SHARD_COUNT" >&2
  exit 1
fi

# List line → test class: drop Theory/display arguments first (they may contain '.'),
# then drop the method name (last dotted segment).
integration_test_class() {
  local line="$1"
  line="${line%%(*}"
  line="${line%% *}"
  sed -E 's/\.[^.]+$//' <<<"$line"
}

mapfile -t CLASSES < <(
  dotnet test "$PROJECT" \
    --configuration "$CONFIGURATION" \
    --no-build \
    --list-tests \
    --filter "Category=Integration" \
    --verbosity quiet \
    | sed -n 's/^ *//p' \
    | grep -E '^Fineage\.' \
    | while read -r line; do integration_test_class "$line"; done \
    | sort -u
)

SHARD_CLASSES=()
for cls in "${CLASSES[@]}"; do
  hash="$(printf '%s' "$cls" | cksum | awk '{print $1}')"
  if (( hash % SHARD_COUNT == SHARD )); then
    SHARD_CLASSES+=("$cls")
  fi
done

if ((${#SHARD_CLASSES[@]} == 0)); then
  echo "shard $SHARD/$SHARD_COUNT: no test classes assigned (unexpected)" >&2
  exit 1
fi

OR_CLAUSES=()
for cls in "${SHARD_CLASSES[@]}"; do
  OR_CLAUSES+=("FullyQualifiedName~${cls}.")
done
FILTER_OR="$(printf '%s|' "${OR_CLAUSES[@]}")"
FILTER_OR="${FILTER_OR%|}"
FILTER="Category=Integration&(${FILTER_OR})"

echo "shard $SHARD/$SHARD_COUNT: ${#SHARD_CLASSES[@]} classes, filter length ${#FILTER}"

RESULTS_DIR="${ROOT}/local-logs/zone-integration-shard-${SHARD}"
mkdir -p "$RESULTS_DIR"
TRX="${RESULTS_DIR}/zone-integration-shard-${SHARD}.trx"
LOG="${RESULTS_DIR}/dotnet-test.log"

set +e
dotnet test "$PROJECT" \
  --configuration "$CONFIGURATION" \
  --no-build \
  --filter "$FILTER" \
  --results-directory "$RESULTS_DIR" \
  --logger "trx;LogFileName=zone-integration-shard-${SHARD}.trx" \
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

EXECUTED=""
if [[ -f "$TRX" ]]; then
  EXECUTED="$(grep -Eo 'executed="[0-9]+"' "$TRX" | head -1 | grep -Eo '[0-9]+' || true)"
fi
if [[ -z "$EXECUTED" || "$EXECUTED" == "0" ]]; then
  fail_shard "TRX reports executed=${EXECUTED:-missing} (filter must not silently run nothing)"
fi

echo "shard $SHARD/$SHARD_COUNT: executed $EXECUTED tests (trx: $TRX, dotnet exit $TEST_EXIT)"

# Propagate test failures after proving the shard actually ran tests.
if (( TEST_EXIT != 0 )); then
  exit "$TEST_EXIT"
fi