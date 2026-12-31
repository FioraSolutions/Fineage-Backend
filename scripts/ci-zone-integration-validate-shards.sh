#!/usr/bin/env bash
# Dry-run: each shard's filter must discover the same tests as a full list (sum == dynamic discover count).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${1:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"
SHARD_COUNT="${2:-8}"
CONFIGURATION="${CONFIGURATION:-Release}"
TEST_FILTER="${3:-Category=Integration}"

# shellcheck source=scripts/ci-zone-shard-common.sh
source "${ROOT}/scripts/ci-zone-shard-common.sh"

cd "$ROOT"
chmod +x scripts/ci-zone-shard-common.sh

dotnet build "$PROJECT" --configuration "$CONFIGURATION" --verbosity minimal >/dev/null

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
BASELINE="${#DISCOVERED[@]}"

mapfile -t CLASSES < <(zone_list_unique_test_classes "$PROJECT" "$CONFIGURATION" "$TEST_FILTER")

build_shard_filter() {
  local shard="$1"
  local shard_classes=()
  while IFS= read -r cls; do
    [[ -n "$cls" ]] && shard_classes+=("$cls")
  done < <(zone_assign_classes_to_shard "$shard" "$SHARD_COUNT" "${CLASSES[@]}")
  zone_build_combined_filter "$TEST_FILTER" "${CLASSES[@]}" -- "${shard_classes[@]}"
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

echo "shard discover sum: $TOTAL (dynamic discover $BASELINE)"
if (( TOTAL != BASELINE )); then
  echo "FAIL: shard filters cover $TOTAL tests, expected $BASELINE (overlap or gap)" >&2
  exit 1
fi
echo "shard validation OK"