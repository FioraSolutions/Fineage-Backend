#!/usr/bin/env bash
# Run one shard of Fineage.Zone.Tests Category=Integration (parallel CI).
set -euo pipefail

SHARD="${1:?shard index 0..N-1}"
SHARD_COUNT="${2:?shard count}"
ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
PROJECT="${3:-tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj}"

exec "${ROOT}/scripts/ci-zone-shard-run.sh" \
  "$SHARD" \
  "$SHARD_COUNT" \
  "Category=Integration" \
  "zone-integration-shard" \
  "$PROJECT"