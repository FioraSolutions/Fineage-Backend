#!/usr/bin/env bash
# Dry-run: each shard's filter must discover the same tests as a full Integration list (sum == baseline).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${1:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"
SHARD_COUNT="${2:-4}"
CONFIGURATION="${CONFIGURATION:-Release}"
BASELINE_FILE="${3:-tests/Fineage.Zone.Tests/IntegrationTestCount.baseline.txt}"

cd "$ROOT"
chmod +x scripts/ci-zone-integration-shard.sh scripts/ci-zone-integration-count-check.sh

./scripts/ci-zone-integration-count-check.sh "$PROJECT" "$BASELINE_FILE"
BASELINE="$(tr -d '[:space:]' < "$BASELINE_FILE")"

dotnet build "$PROJECT" --configuration "$CONFIGURATION" --verbosity minimal >/dev/null

integration_test_class() {
  local line="$1"
  line="${line%%(*}"
  line="${line%% *}"
  sed -E 's/\.[^.]+$//' <<<"$line"
}

build_shard_filter() {
  local shard="$1"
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
  local or='' cls hash
  for cls in "${CLASSES[@]}"; do
    hash="$(printf '%s' "$cls" | cksum | awk '{print $1}')"
    if (( hash % SHARD_COUNT == shard )); then
      or+="FullyQualifiedName~${cls}.|"
    fi
  done
  or="${or%|}"
  echo "Category=Integration&(${or})"
}

TOTAL=0
for ((shard = 0; shard < SHARD_COUNT; shard++)); do
  FILTER="$(build_shard_filter "$shard")"
  COUNT="$(
    dotnet test "$PROJECT" \
      --configuration "$CONFIGURATION" \
      --no-build \
      --list-tests \
      --filter "$FILTER" \
      --verbosity quiet \
      | sed -n 's/^ *//p' \
      | grep -cE '^Fineage\.' || true
  )"
  echo "shard $shard/$SHARD_COUNT discover: $COUNT tests (filter length ${#FILTER})"
  if [[ "$COUNT" == "0" ]]; then
    echo "FAIL: shard $shard filter discovers zero tests" >&2
    echo "filter=$FILTER" >&2
    exit 1
  fi
  TOTAL=$((TOTAL + COUNT))
done

echo "shard discover sum: $TOTAL (baseline $BASELINE)"
if (( TOTAL != BASELINE )); then
  echo "FAIL: shard filters cover $TOTAL tests, expected $BASELINE (overlap or gap)" >&2
  exit 1
fi
echo "shard validation OK"