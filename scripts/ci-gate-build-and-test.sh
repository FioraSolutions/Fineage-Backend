#!/usr/bin/env bash
# Aggregate build-and-test.yml results (PR B). Does not replace branch protection yet (PR C).
set -euo pipefail

failures=()

note() {
  echo "$*" >&2
}

# result must be success, or skipped when allow_skip=true
require_job() {
  local label="$1"
  local result="$2"
  local allow_skip="${3:-false}"
  if [[ "$result" == "success" ]]; then
    return 0
  fi
  if [[ "$allow_skip" == true && "$result" == "skipped" ]]; then
    return 0
  fi
  failures+=("${label}: ${result}")
}

# continue-on-error jobs: surface status; do not fail the gate until PR C retargets branch protection.
advisory_job() {
  local label="$1"
  local result="$2"
  if [[ "$result" == "failure" || "$result" == "cancelled" ]]; then
    note "advisory ${label}: ${result} (continue-on-error until PR C)"
  fi
}

CHANGE_SCOPE_RESULT="${CHANGE_SCOPE_RESULT:?}"
BOTS_ONLY="${BOTS_ONLY:?}"
FULL_CI="${FULL_CI:?}"
EVENT_NAME="${GITHUB_EVENT_NAME:?}"
BASE_REF="${GITHUB_BASE_REF:-}"

require_job change-scope "$CHANGE_SCOPE_RESULT" false

if [[ "$CHANGE_SCOPE_RESULT" != success ]]; then
  note "change-scope did not succeed; refusing to treat skipped heavy jobs as intentional"
  printf '%s\n' "${failures[@]}"
  exit 1
fi

is_dev_pr=false
if [[ "$EVENT_NAME" == pull_request && "$BASE_REF" == dev ]]; then
  is_dev_pr=true
fi

require_job no-committed-postgres-tls "${JOB_NO_COMMITTED_POSTGRES_TLS:?}"

if [[ "$BOTS_ONLY" == true ]]; then
  require_job unit-qa-bots "${JOB_UNIT_QA_BOTS:?}"
  require_job fast-unit-tests "${JOB_FAST_UNIT_TESTS:-skipped}" true
  require_job zone-fast-unit-discover "${JOB_ZONE_FAST_UNIT_DISCOVER:-skipped}" true
  require_job unit-zone "${JOB_UNIT_ZONE:-skipped}" true
  require_job zone-fast-unit-trx-check "${JOB_ZONE_FAST_UNIT_TRX_CHECK:-skipped}" true
  if [[ "$is_dev_pr" == true ]]; then
    require_job integration-handoff-postgres "${JOB_INTEGRATION_HANDOFF_POSTGRES:-skipped}" true
    require_job zone-integration-discover "${JOB_ZONE_INTEGRATION_DISCOVER:-skipped}" true
    require_job zone-integration "${JOB_ZONE_INTEGRATION:-skipped}" true
    require_job zone-integration-trx-check "${JOB_ZONE_INTEGRATION_TRX_CHECK:-skipped}" true
    advisory_job qa-smoke "${JOB_QA_SMOKE:-skipped}"
    advisory_job zone-integration "${JOB_ZONE_INTEGRATION:-skipped}"
  fi
else
  require_job fast-unit-tests "${JOB_FAST_UNIT_TESTS:?}"
  require_job unit-qa-bots "${JOB_UNIT_QA_BOTS:-skipped}" true
  require_job zone-fast-unit-discover "${JOB_ZONE_FAST_UNIT_DISCOVER:?}"
  require_job unit-zone "${JOB_UNIT_ZONE:?}"
  require_job zone-fast-unit-trx-check "${JOB_ZONE_FAST_UNIT_TRX_CHECK:?}"
  if [[ "$is_dev_pr" == true ]]; then
    require_job integration-handoff-postgres "${JOB_INTEGRATION_HANDOFF_POSTGRES:?}"
    require_job zone-integration-discover "${JOB_ZONE_INTEGRATION_DISCOVER:?}"
    require_job zone-integration-trx-check "${JOB_ZONE_INTEGRATION_TRX_CHECK:?}"
    advisory_job zone-integration "${JOB_ZONE_INTEGRATION:?}"
    advisory_job qa-smoke "${JOB_QA_SMOKE:?}"
  fi
fi

if ((${#failures[@]} > 0)); then
  note "ci-gate failures:"
  printf '  - %s\n' "${failures[@]}" >&2
  exit 1
fi

echo "ci-gate OK (bots_only=${BOTS_ONLY}, full_ci=${FULL_CI})"