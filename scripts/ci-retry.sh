#!/usr/bin/env bash
# Shared retry for CI downloads (curl) and GitHub API calls (gh).
#
# Why: on 2026-12-09 pr-sanity failed in "Client guards" with
# `curl: (22) The requested URL returned error: 429` while fetching lzo-core from
# repo1.maven.org. One transient rate limit should not fail a required check.
#
# Usage:
#   scripts/ci-retry.sh curl -fsSL -o out URL
#   scripts/ci-retry.sh gh api repos/OWNER/REPO/...
#
# Retries on HTTP 429 and 5xx and on curl transient network errors (timeouts, refused,
# partial transfer), with exponential backoff (5s, 10s, 20s, 40s, 60s cap). Any other
# failure (404, auth) exits immediately with the original status. When GH_TOKEN /
# GITHUB_TOKEN is set, curl calls to api.github.com / github.com get it as a Bearer header.

set -uo pipefail

max_attempts="${CI_RETRY_ATTEMPTS:-6}"
delay="${CI_RETRY_DELAY:-5}"
max_delay="${CI_RETRY_MAX_DELAY:-60}"

if [[ $# -eq 0 ]]; then
  echo "ci-retry: usage: ci-retry.sh <curl|gh> [args...]" >&2
  exit 2
fi

tool="$1"
token="${GH_TOKEN:-${GITHUB_TOKEN:-}}"

auth_args=()
if [[ "$tool" == "curl" && -n "$token" ]]; then
  for arg in "$@"; do
    if [[ "$arg" == https://api.github.com/* || "$arg" == https://github.com/* ]]; then
      auth_args=(-H "Authorization: Bearer $token")
      break
    fi
  done
fi

attempt=1
while true; do
  stderr_file="$(mktemp)"
  "$@" "${auth_args[@]}" 2> >(tee "$stderr_file" >&2)
  status=$?
  # give tee a moment to flush
  sleep 0.2
  if [[ $status -eq 0 ]]; then
    rm -f "$stderr_file"
    exit 0
  fi

  retryable=false
  case "$tool" in
    curl)
      # 22 = HTTP error >= 400 (with -f); 6/7/18/28/35/52/55/56 = transient network errors.
      if [[ $status -eq 22 ]]; then
        if grep -Eq "returned error: (429|5[0-9][0-9])" "$stderr_file"; then retryable=true; fi
      elif [[ " 6 7 18 28 35 52 55 56 " == *" $status "* ]]; then
        retryable=true
      fi
      ;;
    gh)
      if grep -Eq "HTTP (429|5[0-9][0-9])|rate limit" "$stderr_file"; then retryable=true; fi
      ;;
    *)
      ;;
  esac
  rm -f "$stderr_file"

  if [[ "$retryable" != true || $attempt -ge $max_attempts ]]; then
    echo "ci-retry: $tool failed with status $status (attempt $attempt/$max_attempts, retryable=$retryable)" >&2
    exit "$status"
  fi
  echo "ci-retry: $tool transient failure (status $status), retry $attempt/$max_attempts in ${delay}s" >&2
  sleep "$delay"
  attempt=$((attempt + 1))
  delay=$((delay * 2))
  if [[ $delay -gt $max_delay ]]; then delay=$max_delay; fi
done
