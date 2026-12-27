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

mapfile -t CLASSES < <(
  dotnet test "$PROJECT" \
    --configuration "$CONFIGURATION" \
    --no-build \
    --list-tests \
    --filter "Category=Integration" \
    --verbosity quiet \
    | sed -n 's/^ *//p' \
    | grep -E '^Fineage\.' \
    | sed -E 's/\.[^.]+$//' \
    | sort -u
)

SHARD_CLASSES=()
for cls in "${CLASSES[@]}"; do
  # Stable shard assignment per test class (methods in a class stay on one runner).
  hash="$(printf '%s' "$cls" | cksum | awk '{print $1}')"
  if (( hash % SHARD_COUNT == SHARD )); then
    SHARD_CLASSES+=("$cls")
  fi
done

if ((${#SHARD_CLASSES[@]} == 0)); then
  echo "shard $SHARD/$SHARD_COUNT: no test classes assigned (unexpected)"
  exit 1
fi

OR_CLAUSES=()
for cls in "${SHARD_CLASSES[@]}"; do
  OR_CLAUSES+=("FullyQualifiedName~${cls}")
done
FILTER_OR="$(printf '%s|' "${OR_CLAUSES[@]}")"
FILTER_OR="${FILTER_OR%|}"
FILTER="Category=Integration&(${FILTER_OR})"

echo "shard $SHARD/$SHARD_COUNT: ${#SHARD_CLASSES[@]} classes, filter length ${#FILTER}"

RESULTS_DIR="${ROOT}/local-logs/zone-integration-shard-${SHARD}"
mkdir -p "$RESULTS_DIR"
TRX="${RESULTS_DIR}/zone-integration-shard-${SHARD}.trx"

dotnet test "$PROJECT" \
  --configuration "$CONFIGURATION" \
  --no-build \
  --filter "$FILTER" \
  --results-directory "$RESULTS_DIR" \
  --logger "trx;LogFileName=zone-integration-shard-${SHARD}.trx" \
  --verbosity minimal \
  --blame-hang \
  --blame-hang-timeout 15m \
  --blame-hang-dump-type none

echo "shard $SHARD/$SHARD_COUNT finished (trx: $TRX)"