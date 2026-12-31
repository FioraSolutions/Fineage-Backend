#!/usr/bin/env bash
# Shell test: TRX aggregate must accumulate totals outside a pipeline subshell.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
# shellcheck source=scripts/ci-zone-shard-common.sh
source "${ROOT}/scripts/ci-zone-shard-common.sh"

tmpdir="$(mktemp -d)"
trap 'rm -rf "$tmpdir"' EXIT

write_trx() {
  local path="$1"
  local executed="$2"
  local skipped="$3"
  cat >"$path" <<EOF
<?xml version="1.0" encoding="utf-8"?>
<TestRun xmlns="http://microsoft.com/schemas/VisualStudio/TeamTest/2010">
  <ResultSummary outcome="Completed">
    <Counters total="$((executed + skipped))" executed="${executed}" passed="${executed}" failed="0" error="0" timeout="0" aborted="0" inconclusive="0" passedButRunAborted="0" notRunnable="0" notExecuted="0" disconnected="0" warning="0" completed="${executed}" inProgress="0" pending="0" skipped="${skipped}" />
  </ResultSummary>
</TestRun>
EOF
}

discover="${tmpdir}/discover"
shard_root="${tmpdir}/shards"
mkdir -p "$discover" "$shard_root"
printf '5\n' >"${discover}/discovered-count.txt"
write_trx "${shard_root}/zone-fast-unit-shard-0.trx" 3 0
write_trx "${shard_root}/zone-fast-unit-shard-1.trx" 2 0

chmod +x "${ROOT}/scripts/ci-zone-shard-trx-aggregate.sh"
"${ROOT}/scripts/ci-zone-shard-trx-aggregate.sh" zone-fast-unit 2 "$discover" "$shard_root" zone-fast-unit-shard

counter="$(zone_trx_counter "${shard_root}/zone-fast-unit-shard-0.trx" executed)"
[[ "$counter" == "3" ]] || {
  echo "zone_trx_counter expected 3, got ${counter:-empty}" >&2
  exit 1
}

# notExecuted must not satisfy executed=
counter_skip="$(zone_trx_counter "${shard_root}/zone-fast-unit-shard-0.trx" skipped)"
[[ "$counter_skip" == "0" ]]

echo "ci-zone-shard-trx-aggregate.test.sh OK"