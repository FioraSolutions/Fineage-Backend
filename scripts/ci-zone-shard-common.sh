#!/usr/bin/env bash
# Shared helpers for Fineage.Zone.Tests CI sharding (fast unit + Integration).
set -euo pipefail

# List line → fully qualified test class (namespace + class name; not a short suffix).
zone_test_class_from_list_line() {
  local line="$1"
  line="${line%%(*}"
  line="${line%% *}"
  sed -E 's/\.[^.]+$//' <<<"$line"
}

# Emit one fully qualified class name per line (sorted unique).
zone_list_unique_test_classes() {
  local project="$1"
  local configuration="$2"
  local filter="$3"
  dotnet test "$project" \
    --configuration "$configuration" \
    --no-build \
    --list-tests \
    --filter "$filter" \
    --verbosity quiet \
    | sed -n 's/^ *//p' \
    | grep -E '^Fineage\.' \
    | while read -r line; do zone_test_class_from_list_line "$line"; done \
    | sort -u
}

# Filter clause: full namespace.class prefix; exclude longer types whose names extend fqcn
# without a dot (e.g. BeastShotParityTests vs BeastShotParityTestsExtended) so vstest
# substring match cannot pull cases into the wrong shard.
zone_fqcn_filter_clause() {
  local fqcn="$1"
  shift
  local all_classes=("$@")
  local clause="FullyQualifiedName~${fqcn}."
  local other
  for other in "${all_classes[@]}"; do
    [[ "$other" == "$fqcn" ]] && continue
    if [[ "$other" == "${fqcn}"* ]] && [[ "$other" != "${fqcn}."* ]]; then
      clause+="&FullyQualifiedName!~${other}."
    fi
  done
  printf '%s' "$clause"
}

zone_assign_classes_to_shard() {
  local shard="$1"
  local shard_count="$2"
  shift 2
  local cls hash
  for cls in "$@"; do
    hash="$(printf '%s' "$cls" | cksum | awk '{print $1}')"
    if (( hash % shard_count == shard )); then
      printf '%s\n' "$cls"
    fi
  done
}

zone_build_combined_filter() {
  local prefix_filter="$1"
  shift
  local all_classes=()
  local shard_classes=()
  local section=all
  local arg
  for arg in "$@"; do
    if [[ "$arg" == "--" ]]; then
      section=shard
      continue
    fi
    if [[ "$section" == all ]]; then
      all_classes+=("$arg")
    else
      shard_classes+=("$arg")
    fi
  done
  local clauses=()
  local cls
  for cls in "${shard_classes[@]}"; do
    clauses+=("$(zone_fqcn_filter_clause "$cls" "${all_classes[@]}")")
  done
  local or_joined
  or_joined="$(printf '%s|' "${clauses[@]}")"
  or_joined="${or_joined%|}"
  printf '%s&(%s)' "$prefix_filter" "$or_joined"
}

zone_trx_counter() {
  local trx="$1"
  local attr="$2"
  local counters_line=""
  counters_line="$(grep -m1 '<Counters ' "$trx" || true)"
  [[ -n "$counters_line" ]] || return 0
  if [[ "$counters_line" =~ (^|[[:space:]])${attr}=\"([0-9]+)\" ]]; then
    echo "${BASH_REMATCH[2]}"
  fi
}

# download-artifact merge-multiple lays TRX files flat under the download path; unmerged
# downloads use one subdirectory per artifact name.
zone_resolve_shard_trx_path() {
  local root="$1"
  local prefix="$2"
  local shard="$3"
  local flat="${root}/${prefix}-${shard}.trx"
  local nested="${root}/${prefix}-${shard}/${prefix}-${shard}.trx"
  if [[ -f "$flat" ]]; then
    printf '%s\n' "$flat"
    return 0
  fi
  if [[ -f "$nested" ]]; then
    printf '%s\n' "$nested"
    return 0
  fi
  echo "FAIL: missing TRX for shard $shard (tried $flat and $nested)" >&2
  if [[ -d "$root" ]]; then
    echo "contents of $root:" >&2
    find "$root" -maxdepth 3 -type f -name '*.trx' | sort >&2 || true
  fi
  return 1
}