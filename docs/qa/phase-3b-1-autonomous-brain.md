# Phase 3b-1 — Deterministic autonomous brain (zero LLM)

**Refs #1565.** Composes Phase 2c behaviors behind a pure C# policy (`QaAutonomousBrainPolicy`).

## Components

| File | Role |
|------|------|
| `Brain/QaAutonomousBrainPolicy.cs` | Priority: **dead → rest → shots → change ground → hunt**; hysteresis rest (30%/90% HP); death cap per ground; clean stops |
| `Brain/QaHumanTiming.cs` | Jitter delays on a **separate RNG** from policy |
| `Brain/AutonomousProgressionBehavior.cs` | `autonomous_progression` step loop + important-event log |
| `Scenarios/local-autonomous-ti-mini.yaml` | Local + **nightly** mini run (not `ci-qa-smoke.sh`) |

## Outcomes

| Result | Meaning |
|--------|---------|
| `Ok` | Target level or normal completion |
| `Stopped` | Clean end: out of money, full bag, decision loop, death cap |
| `ConfigurationError` | Missing merchant / hunting ground / catalog — **not** `Refused` |
| `Refused` | Server rejected an action |

Selling loot is **out of scope** for 3b-1; insufficient adena or a full bag ends the run with `Stopped`.

## Nightly

`scripts/ci-qa-autonomous-nightly.sh` runs `local-autonomous-ti-mini.yaml`. Wired in `.github/workflows/build-and-test.yml` as job `qa-autonomous-nightly` on `schedule`, `workflow_dispatch`, and `main` push (same cadence as `qa-soak-50`).

## Local

```bash
export FINEAGE_STARTING_LEVEL=10 FINEAGE_ZONE_LOADTEST_TELEPORT=1 FINEAGE_GEODATA_REQUIRED=0
./scripts/run-local-net.sh start
dotnet run --project tools/Fineage.QaBots.Runner -- run \
  --scenario tools/Fineage.QaBots/Scenarios/local-autonomous-ti-mini.yaml \
  --report-dir local-logs/qa-autonomous
./scripts/run-local-net.sh stop
```

## Tests

`tests/Fineage.QaBots.Tests/Brain/QaAutonomousBrainPolicyTests.cs` — policy unit tests and simulated decision sequences (no live Login/Zone).