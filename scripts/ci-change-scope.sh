#!/usr/bin/env bash
# Classify CI scope for build-and-test.yml (PR B fast path vs full suite).
# Emits GITHUB_OUTPUT (or stdout) keys: full_ci, bots_only, scope_reason.
set -euo pipefail

MODE="${1:?mode: pr|push|other}"
BASE_REF="${2:-}"

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
cd "$ROOT"

emit() {
  local key="$1"
  local value="$2"
  if [[ -n "${GITHUB_OUTPUT:-}" ]]; then
    if [[ "$key" == scope_reason ]]; then
      {
        printf '%s<<EOF_SCOPE\n' "$key"
        printf '%s\n' "$value"
        printf 'EOF_SCOPE\n'
      } >>"$GITHUB_OUTPUT"
    else
      printf '%s=%s\n' "$key" "$value" >>"$GITHUB_OUTPUT"
    fi
  fi
  printf '%s=%s\n' "$key" "$value"
}

# PR bots-only allowlist (prefix match). Anything else, including paths under src/, forces full_ci.
is_allowed_bots_path() {
  local path="$1"
  case "$path" in
    tools/Fineage.QaBots/*) return 0 ;;
    tests/Fineage.QaBots.Tests/*) return 0 ;;
    docs/qa/*) return 0 ;;
    *) return 1 ;;
  esac
}

if [[ "$MODE" == push || "$MODE" == other ]]; then
  emit full_ci true
  emit bots_only false
  emit scope_reason "${MODE}: always run full test suite"
  exit 0
fi

if [[ "$MODE" != pr ]]; then
  echo "unknown mode: $MODE" >&2
  exit 1
fi

if [[ -z "$BASE_REF" ]]; then
  echo "BASE_REF required for pr mode" >&2
  exit 1
fi

git fetch origin "$BASE_REF" --depth=1 2>/dev/null || git fetch origin "$BASE_REF"

mapfile -t CHANGED < <(git diff --name-only --no-renames "origin/${BASE_REF}...HEAD")

if ((${#CHANGED[@]} == 0)); then
  emit full_ci true
  emit bots_only false
  emit scope_reason 'pr: empty diff (treat as full suite)'
  exit 0
fi

bots_only=true
violations=()
for path in "${CHANGED[@]}"; do
  if is_allowed_bots_path "$path"; then
    continue
  fi
  bots_only=false
  violations+=("$path")
done

if [[ "$bots_only" == true ]]; then
  emit full_ci false
  emit bots_only true
  emit scope_reason "pr: only QaBots/docs/qa paths changed (${#CHANGED[@]} files)"
else
  emit full_ci true
  emit bots_only false
  if ((${#violations[@]} > 20)); then
    emit scope_reason "pr: non-bots paths (${#violations[@]} violations, first: ${violations[0]})"
  else
    joined="$(printf '%s;' "${violations[@]}")"
    joined="${joined%;}"
    emit scope_reason "pr: non-bots paths: ${joined}"
  fi
fi