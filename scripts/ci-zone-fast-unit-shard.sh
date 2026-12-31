#!/usr/bin/env bash
# Run one shard of Fineage.Zone.Tests fast unit tests (FAST_TEST_FILTER).
set -euo pipefail

SHARD="${1:?shard index 0..N-1}"
SHARD_COUNT="${2:?shard count}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${3:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"
TEST_FILTER="${FAST_TEST_FILTER:-${TEST_FILTER:-Category!=Slow&Category!=Integration&Category!=Load&Category!=perf}}"

exec "${ROOT}/scripts/ci-zone-shard-run.sh" \
  "$SHARD" \
  "$SHARD_COUNT" \
  "$TEST_FILTER" \
  "zone-fast-unit-shard" \
  "$PROJECT"