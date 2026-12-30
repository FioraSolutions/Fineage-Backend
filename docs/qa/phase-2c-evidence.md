# Phase 2c evidence — 50-bot QA soak (PR 2c-1)

## Scope

`tools/Fineage.QaBots` **soak-50-2c** scenario: 50 headless `qabot` clients, wall-clock soak loop, live Prometheus sampling, schema **v3** `qa-report.json` with `perf`, `zoneBaseline`, and `runnerHealth`.

No `src/` changes — perf gates reuse `Fineage.LoadTest.Reporting.PerformanceGates` with profile **`bots-50-town`**:

| Gate | Limit |
|------|--------|
| Tick p99 (default scenario table) | 200 ms |
| Command→mailboxes p99 (`bots-50-town`) | **150 ms** |
| Economy ledger violations | 0 |
| Login/Zone log `Error` | 0 unallowlisted (`QaServerLogGate`) |

## Known perf regression [#1576](https://github.com/FioraSolutions/Fineage-Backend/issues/1576)

When soak perf gates fail with **tick p99**, **command→mailboxes p99**, or **tick max** symptoms, `qa-report.json` sets `perf.perfFailureMayBeIssue1576: true` and `qa-report.md` links #1576. This does **not** waive the gate — it makes a red soak attributable to the open load-test regression (`flush_dirty_inventory` / steady tick p99 on `dev`) instead of a mystery QA failure.

## Post-logout baseline

After all bots disconnect, the runner waits `baselineSettleSeconds`, then checks Zone Prometheus **workload proxies** (no per-entity gauge without server export):

- `fineage_zone_online`
- `fineage_connections{endpoint="zone"}`
- `fineage_command_ingress_queued`
- `fineage_persist_pending`
- Zone process RSS (when `--zone-pid` is supplied), using the same RSS growth tolerances as load-test gates.

## Runner overload

`runnerHealth` records max 1 s heartbeat lag vs wall clock (limit `runnerOverloadLagMs` in YAML) and `HostPauseDetector` episodes.

## CI / nightly cadence

| Trigger | Script | Default soak wall clock |
|---------|--------|-------------------------|
| `dev` PR with label **`perf`** | `scripts/ci-qa-soak-50.sh` | **300 s** (`FINEAGE_QA_SOAK_SECONDS`) |
| Nightly on **`main`** | same job in `build-and-test.yml` | **3600 s** (set env in workflow) |

**GitHub Actions scheduled workflows run only from the repository default branch (`main`).** A `schedule` trigger on `dev` alone will not fire; soak nightly is wired on `main` push/schedule (and `workflow_dispatch`).

## Local repro

```bash
export FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX=qabot
export FINEAGE_LOGIN_LOADTEST_PASSWORD="$(openssl rand -base64 24 | tr -d '\n')"
export FINEAGE_STARTING_LEVEL=1
export FINEAGE_QA_SOAK_SECONDS=300
./scripts/run-local-net.sh start
dotnet build tools/Fineage.QaBots.Runner -c Release
dotnet tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll run \
  --scenario tools/Fineage.QaBots/Scenarios/soak-50-2c.yaml \
  --report-dir local-logs/qa/soak-50 \
  --run-id "$(date +%s)" \
  --login-log local-logs/login-net.log \
  --zone-log local-logs/zone-net.log \
  --zone-pid "$(cat local-logs/zone-net.pid)" \
  --require-perf-gates
./scripts/run-local-net.sh stop
```