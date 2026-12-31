#!/usr/bin/env bash
# Dry-run fast unit shards (sum of per-shard discover == full discover).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${1:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"
SHARD_COUNT="${2:-4}"
CONFIGURATION="${CONFIGURATION:-Release}"
TEST_FILTER="${FAST_TEST_FILTER:-Category!=Slow&Category!=Integration&Category!=Load&Category!=perf}"

exec "${ROOT}/scripts/ci-zone-integration-validate-shards.sh" "$PROJECT" "$SHARD_COUNT" "$TEST_FILTER"