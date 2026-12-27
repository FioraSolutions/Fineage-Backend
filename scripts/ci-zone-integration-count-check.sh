#!/usr/bin/env bash
# Verify Category=Integration discovery count for Fineage.Zone.Tests matches the frozen baseline.
# A filter typo that runs zero tests usually still "passes"; this gate fails when the count drops or drifts.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${1:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"
BASELINE_FILE="${2:-tests/Fineage.Zone.Tests/IntegrationTestCount.baseline.txt}"
CONFIGURATION="${CONFIGURATION:-Release}"

cd "$ROOT"

if [[ ! -f "$BASELINE_FILE" ]]; then
  echo "missing baseline file: $BASELINE_FILE" >&2
  exit 1
fi

BASELINE="$(tr -d '[:space:]' < "$BASELINE_FILE")"
if ! [[ "$BASELINE" =~ ^[0-9]+$ ]]; then
  echo "baseline is not an integer: $BASELINE_FILE" >&2
  exit 1
fi

dotnet build "$PROJECT" --configuration "$CONFIGURATION" --verbosity minimal

mapfile -t DISCOVERED < <(
  dotnet test "$PROJECT" \
    --configuration "$CONFIGURATION" \
    --no-build \
    --list-tests \
    --filter "Category=Integration" \
    --verbosity quiet \
    | sed -n 's/^ *//p' \
    | grep -E '^Fineage\.'
)

ACTUAL="${#DISCOVERED[@]}"
echo "zone-integration discover: $ACTUAL tests (baseline $BASELINE)"

if (( ACTUAL < BASELINE )); then
  echo "FAIL: discovered $ACTUAL Category=Integration tests, below baseline $BASELINE (filter typo or deleted tests?)" >&2
  exit 1
fi

if (( ACTUAL != BASELINE )); then
  echo "FAIL: discovered $ACTUAL tests but baseline is $BASELINE." >&2
  echo "Update $BASELINE_FILE in the same PR when adding or removing Integration tests." >&2
  exit 1
fi

echo "zone-integration count check OK ($ACTUAL)"