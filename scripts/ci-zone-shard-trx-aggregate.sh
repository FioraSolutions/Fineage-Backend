#!/usr/bin/env bash
# Compare discover count to sum(executed + skipped) across shard TRX files.
set -euo pipefail

GROUP="${1:?group label matching discover artifact e.g. zone-fast-unit}"
SHARD_COUNT="${2:?number of shards}"
DISCOVER_DIR="${3:?directory with discovered-count.txt}"
SHARD_ARTIFACT_ROOT="${4:?parent dir containing ${GROUP}-shard-<n>/ folders}"
TRX_BASENAME_PREFIX="${5:-${GROUP}-shard}"

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
# shellcheck source=scripts/ci-zone-shard-common.sh
source "${ROOT}/scripts/ci-zone-shard-common.sh"

if ! [[ "$SHARD_COUNT" =~ ^[0-9]+$ ]]; then
  echo "shard count must be an integer" >&2
  exit 1
fi

COUNT_FILE="${DISCOVER_DIR}/discovered-count.txt"
if [[ ! -f "$COUNT_FILE" ]]; then
  echo "missing discover count: $COUNT_FILE" >&2
  exit 1
fi
DISCOVERED="$(tr -d '[:space:]' <"$COUNT_FILE")"
if ! [[ "$DISCOVERED" =~ ^[0-9]+$ ]]; then
  echo "invalid discovered count in $COUNT_FILE" >&2
  exit 1
fi

SUMMARY="${DISCOVER_DIR}/shard-trx-summary.tsv"
printf 'shard\texecuted\tskipped\taccounted\n' >"$SUMMARY"

SHARD_EXPECTED_FILE="${DISCOVER_DIR}/shard-test-counts.tsv"
TOTAL_ACCOUNTED=0
for ((shard = 0; shard < SHARD_COUNT; shard++)); do
  if ! trx="$(zone_resolve_shard_trx_path "$SHARD_ARTIFACT_ROOT" "$TRX_BASENAME_PREFIX" "$shard")"; then
    exit 1
  fi
  executed="$(zone_trx_counter "$trx" executed)"
  skipped="$(zone_trx_counter "$trx" skipped)"
  if [[ -z "$executed" ]]; then
    echo "FAIL: shard $shard TRX missing executed count: $trx" >&2
    exit 1
  fi
  if [[ "$executed" == "0" ]]; then
    echo "FAIL: shard $shard executed zero tests (trx: $trx)" >&2
    exit 1
  fi
  skipped="${skipped:-0}"
  accounted=$((executed + skipped))
  if [[ -f "$SHARD_EXPECTED_FILE" ]]; then
    expected="$(
      awk -F '\t' -v s="$shard" 'NR > 1 && $1 == s { print $2; exit }' "$SHARD_EXPECTED_FILE"
    )"
    if [[ -n "$expected" && "$accounted" != "$expected" ]]; then
      echo "FAIL: shard $shard TRX accounted $accounted != discover shard-test-count $expected" >&2
      exit 1
    fi
  fi
  TOTAL_ACCOUNTED=$((TOTAL_ACCOUNTED + accounted))
  printf '%s\t%s\t%s\t%s\n' "$shard" "$executed" "$skipped" "$accounted" >>"$SUMMARY"
done

cat "$SUMMARY"

echo "${GROUP} discovered tests: $DISCOVERED"
echo "${GROUP} sum(executed+skipped) across shards: $TOTAL_ACCOUNTED"

if (( TOTAL_ACCOUNTED != DISCOVERED )); then
  echo "FAIL: ${GROUP} shard TRX total $TOTAL_ACCOUNTED != discovered $DISCOVERED (gap, overlap, or wrong filter)" >&2
  exit 1
fi

echo "${GROUP} TRX aggregate OK ($DISCOVERED tests across $SHARD_COUNT shards)"