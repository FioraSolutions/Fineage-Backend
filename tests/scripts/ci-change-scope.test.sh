#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
cd "$ROOT"
chmod +x scripts/ci-change-scope.sh

tmp="$(mktemp -d)"
trap 'rm -rf "$tmp"' EXIT

git clone --quiet "$ROOT" "$tmp/repo"
cp "$ROOT/scripts/ci-change-scope.sh" "$tmp/repo/scripts/ci-change-scope.sh"
chmod +x "$tmp/repo/scripts/ci-change-scope.sh"
cd "$tmp/repo"

run_scope() {
  unset GITHUB_OUTPUT
  scripts/ci-change-scope.sh "$@"
}

test_push_full() {
  out="$(run_scope push)"
  grep -q 'full_ci=true' <<<"$out"
  grep -q 'bots_only=false' <<<"$out"
}

prepare_pr_base() {
  git branch -f dev HEAD
  git checkout -q -b work
}

test_allowlist_only() {
  prepare_pr_base
  mkdir -p tools/Fineage.QaBots docs/qa tests/Fineage.QaBots.Tests
  echo x > tools/Fineage.QaBots/touch.txt
  echo y > docs/qa/touch.md
  git add tools/Fineage.QaBots/touch.txt docs/qa/touch.md
  git commit -q -m test
  out="$(run_scope pr dev)"
  grep -q 'bots_only=true' <<<"$out"
  grep -q 'full_ci=false' <<<"$out"
}

test_src_forces_full() {
  git checkout -q dev
  git checkout -q -b work-src
  mkdir -p src/Fineage.Zone
  echo // z > src/Fineage.Zone/Touch.cs
  git add src/Fineage.Zone/Touch.cs
  git commit -q -m src
  out="$(run_scope pr dev)"
  grep -q 'bots_only=false' <<<"$out"
  grep -q 'full_ci=true' <<<"$out"
}

test_push_full
test_allowlist_only
test_src_forces_full
echo "ci-change-scope.test.sh OK"