#!/usr/bin/env bash
# Append one KEY=VALUE to GITHUB_ENV (delimiter-safe for semicolons). When GITHUB_ENV is unset, print export lines.
set -euo pipefail

ci_github_env_set() {
  local name="${1:?variable name required}"
  local value="${2-}"

  if [[ -z "${GITHUB_ENV:-}" ]]; then
    printf 'export %s=%q\n' "$name" "$value"
    return 0
  fi

  local delimiter="FINEAGE_ENV_${name}_EOF"
  while [[ "$value" == *"${delimiter}"* ]]; do
    delimiter="${delimiter}_X"
  done

  {
    printf '%s<<%s\n' "$name" "$delimiter"
    printf '%s\n' "$value"
    printf '%s\n' "$delimiter"
  } >>"$GITHUB_ENV"
}

if [[ "${BASH_SOURCE[0]}" == "${0}" ]]; then
  ci_github_env_set "$@"
fi