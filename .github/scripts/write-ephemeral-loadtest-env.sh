#!/usr/bin/env bash
# Write ephemeral handoff and load-test passwords to GITHUB_ENV without logging values.
set -euo pipefail
handoff="$(openssl rand -base64 48 | tr -d $'\n')"
loadtest_pw="$(openssl rand -base64 24 | tr -d $'\n')"
printf '%s\n' "::add-mask::${handoff}" "::add-mask::${loadtest_pw}"
printf '%s\n' "FINEAGE_HANDOFF_SECRET=${handoff}" "FINEAGE_LOGIN_LOADTEST_PASSWORD=${loadtest_pw}" >> "${GITHUB_ENV:?GITHUB_ENV is required}"