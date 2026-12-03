#!/usr/bin/env bash
# Point test runs: one test, one class, or one project, without waiting for the whole solution suite.
#
#   scripts/t.sh NetPvpPkWireTests                    # every test in a class (seconds, not minutes)
#   scripts/t.sh NetPvpPkWireTests.The_flag_blinks    # one test (substring of the full name)
#   scripts/t.sh -n 10 NetPvpPkWireTests.The_flag     # ten runs, to shake a flake out
#   scripts/t.sh -p tests/Fineage.Net.Tests/Fineage.Net.Tests.csproj   # another project
#   scripts/t.sh -c Integration                       # a whole xUnit trait category
#   scripts/t.sh -a                                   # the whole project (slow; only at the end)
#
# Builds once (a cached build is under a second), then runs with --no-build. Anything after `--` goes to
# dotnet test, e.g. `scripts/t.sh NetBossTests -- --logger "console;verbosity=detailed"`.
set -uo pipefail

repo_root="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$repo_root"

project="tests/Fineage.Zone.Tests/Fineage.Zone.Tests.csproj"
filter=""
iterations=1
build=1
declare -a passthrough=()

while [ $# -gt 0 ]; do
  case "$1" in
    -p) project="$2"; shift 2 ;;
    -c) filter="Category=$2"; shift 2 ;;
    -n) iterations="$2"; shift 2 ;;
    --no-build) build=0; shift ;;
    -a) filter=""; shift ;;
    -h|--help) sed -n '2,11p' "${BASH_SOURCE[0]}" | sed 's/^# \{0,1\}//'; exit 0 ;;
    --) shift; passthrough=("$@"); break ;;
    *)
      # A bare name means "class or test name contains this"; a filter the caller already wrote in full is
      # passed through untouched (it may carry ~, =, or | for several classes).
      if [[ "$1" == *"~"* || "$1" == *"="* || "$1" == *"|"* ]]; then
        filter="$1"
      else
        filter="FullyQualifiedName~$1"
      fi
      shift ;;
  esac
done

echo "project: $project"
echo "filter : ${filter:-<whole project>}"
[ "$iterations" -gt 1 ] && echo "runs   : $iterations"
echo

if [ "$build" -eq 1 ]; then
  if ! dotnet build "$project" -v q --nologo 2>&1 | rg "error|Build succeeded" | head -5; then
    echo "build failed" >&2
    exit 1
  fi
fi

declare -a args=(dotnet test "$project" --nologo -v q --no-build)
[ -n "$filter" ] && args+=(--filter "$filter")
args+=("${passthrough[@]}")

failures=0
for run in $(seq 1 "$iterations"); do
  [ "$iterations" -gt 1 ] && echo "=== run $run / $iterations ==="
  start=$(date +%s)
  log="/tmp/fineage-t-$$-$run.log"

  "${args[@]}" > "$log" 2>&1
  status=$?

  rg "Passed!|Failed!" "$log" | tail -1
  if [ "$status" -ne 0 ]; then
    failures=$((failures + 1))
    echo "--- FAILED (full trace: $log) ---"
    rg -A 10 "^\s+Failed Fineage" "$log" | head -50
  fi
  echo "elapsed $(( $(date +%s) - start ))s"
done

if [ "$failures" -ne 0 ]; then
  echo
  echo "$failures of $iterations run(s) failed"
  exit 1
fi
