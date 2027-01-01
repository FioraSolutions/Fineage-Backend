# Headless QA bots (`Fineage.QaBots`)

Deterministic, zero-LLM C# bots that exercise the real Login + Zone Net protocol (same as production clients). They are **not** the Unity client and **not** the HTTP **Agent Gate** stack (`Fineage.Agent.*`).

| Stack | Role |
|-------|------|
| `Fineage.LoadTest` | Perf/soak, weighted random actions, AOI consistency oracle |
| `Fineage.QaBots` | Scenario-driven QA, invariants, structured `qa-report.json` |
| `Fineage.Agent.*` | LLM/tool Agent Gate (credentials, JSON contracts, zone read/write for AI players) |

PR **1a** covers movement, combat, loot, equip, rest, relog, and persistence checks. PR **1b** adds server-HTML NPC dialog navigation, quest-step observation (`QuestList`), smoke **smoke-1b** (Q101 start at level 10 — Roien is blocked by T0 at level 9), and nightly/local **q101-full** (level 1→complete).

PR **2b** adds party invite/answer (auto-accept **off** unless `FINEAGE_LOADTEST_AUTO_ACCEPT_PARTY=1` or heavy-play party modes), aCis party XP + clan rule oracles, scenarios **smoke-2b-party-mini** and **smoke-2b-clan-mini**, and nightly **nightly-clan-zone-restart** (#1568).

PR **2a** adds aCis-only class/skill oracles (`ref/acis-382-stable/data/xml/classes/` + skill XML), multi-bot hunting lanes, skill verification (MP + effect + reuse gate), weapon refusal checks, mandatory server log gate, and scenarios **smoke-2a-mini** (3 bots, runs after **smoke-1b** in CI by default) and **smoke-2a-starters** (9 base classes, local/nightly).

PR **2c-2a** adds grind/economy/travel **aCis oracles** (npc kill XP/SP + level-gap penalty, death exp loss, `HuntingGroundCatalog`, `GatekeeperRoutes` vs `teleportLocations.xml`, `AcisShopPriceOracle`) and `QaActionChannel` travel/economy/shot SDK helpers. PR **2c-2b** wires the scenario brain (`assert_acis_kill_reward`, `grind_hunting_ground`, merchant buy, soulshot verify, optional `gatekeeper_travel`) and **smoke-2c-mini** in CI. See `docs/qa/phase-2c-2a-oracles.md` and `docs/qa/phase-2c-2b-scenario-brain.md`.

PR **2c-1** adds **soak-50-2c** (50 bots, wall-clock soak loop, schema v3 `qa-report.json` with `perf` / `zoneBaseline` / `runnerHealth`). CI: `qa-soak-50` job on `dev` PRs labeled **`perf`** (300 s) and on **`main`** schedule/push (3600 s). See `docs/qa/phase-2c-evidence.md`. Scheduled GitHub workflows only run from the default branch (`main`).

Phase **3b-2** adds offline **life review** digests on a configurable interval (`FINEAGE_QA_LIFE_REVIEW_INTERVAL_SECONDS`), separate `supervisor-reviews/` artifacts, and short-run incomplete windows. See `docs/qa/phase-3b-2-life-review.md`.

PR **3a** adds an offline AI **supervisor** hook (no HTTP/LLM in CI): background `EvaluateAnomalyAsync`, dual traces (60s outbound protocol + 20-event high-signal ring), displacement stall detection with per-behavior `ActivityExpectation`, and always-on `supervisor-repro/` JSON artifacts. Set `FINEAGE_QA_SUPERVISOR` to `disabled` | `noop` | `offline` (default) | `record` (unknown values fail fast at runner start).

PR **3a-2** adds optional **HTTP** supervisor mode for manual triage (`FINEAGE_QA_SUPERVISOR=http` with `FINEAGE_QA_SUPERVISOR_HTTP_ENDPOINT` + `FINEAGE_QA_SUPERVISOR_HTTP_TOKEN`): runner **fail-fast** validates mode, HTTPS/localhost URL, and bearer token shape (no secrets logged). HTTPS-only (HTTP allowed on localhost only), no redirects, **5 s** per-call HTTP timeout (headers+body), leaving room to finish inside the **8 s** supervisor drain budget, bounded response bodies, bearer auth never logged, outbound request + inbound AI text artifact-guarded (forbidden AI text discarded, offline kept), allowlisted classifications only, offline oracle proofs skip HTTP, at most **32** HTTP calls started per run with **2** concurrent evaluations (`ExternalCallsStarted` / `ExternalCallsCompleted` in `qa-report.json`), and every repro response records `source` as `http` | `offline` | `offline_fallback`. AI cannot override a proven oracle `server_bug` or fail a run on AI-only `server_bug`. Anomaly HTTP supervisors do not send life reviews (those stay offline on the 3b-2 path).

**QA panel** (`Fineage.QaBots.Panel`) is a 24/7 orchestrator plus loopback web UI: it reuses `QaSupervisorHost`, `QaSupervisorBridge`, `QaLifeReviewHost`, and `autonomous_progression` with per-bot restart/backoff and OpenAI-compatible supervisor settings (hot-reload). See `docs/qa/panel-orchestrator.md`.
## Command success criteria (`QaActionChannel`)

`Ok` means an **observed effect**, not merely that a packet was sent.

| Command | `Ok` when | Normal `Refused` | `Timeout` when |
|---------|-----------|------------------|----------------|
| `MoveToAsync` | Self moves ≥40 units toward the waypoint, or ends within 180 units of destination | Zone `Reject` on move | No position advance before budget |
| `AttackAsync` | `AttackState` fanout closes pending attack, or kill count increases | `target`, `attack`, … | No fanout/kill before budget |
| `AttackUntilKillAsync` | Kill count increases (one select+attack burst, no command spam) | `target`, `attack`, `disconnect`, … | No kill before budget |
| `PickupAsync` | Adena or bag item count increases | `pickup`, `range`, … | Inventory unchanged before budget |
| `UseItemAsync` | Equipped slot count or paperdoll signature changes | `use_item` / `bad_request` / … | Paperdoll unchanged before budget |
| `SitRestAsync` | `ChangeWaitType` (sit) or `SocialAction` received | `sit rejected` via `Reject` | No sit feedback before budget |
| `RelogAsync` | Relog handshake completes and level matches pre-relog | Login/enter errors (surfaced as exception → failure) | Handshake or re-enter exceeds budget |
| `QuestDialogAsync` | Quest journal `cond` reaches target (optional quest item in bag) | `missing_quest_link`, `reject`, `disconnect` | `cond`/item goal not met before budget |

## Run PR 1b smoke locally

```bash
export FINEAGE_LOGIN_LOADTEST_ACCOUNT_PREFIX=qabot
export FINEAGE_LOGIN_LOADTEST_PASSWORD="$(openssl rand -base64 24 | tr -d '\n')"
export FINEAGE_STARTING_LEVEL=10
export FINEAGE_TRAINER_SP_LEARN=0
# Do not set FINEAGE_ZONE_LOADTEST_COMBAT. Set FINEAGE_ZONE_LOADTEST_TELEPORT=1 for soak/hub scenarios that
# place bots at scenario spawn, or for smoke-2b-* (requireLoadtestSpawnRelocate in YAML).
./scripts/run-local-net.sh start
dotnet build tools/Fineage.QaBots.Runner -c Release
dotnet tools/Fineage.QaBots.Runner/bin/Release/net10.0/Fineage.QaBots.Runner.dll run \
  --scenario tools/Fineage.QaBots/Scenarios/smoke-1b.yaml \
  --report-dir local-logs/qa/smoke-1b \
  --run-id "$(date +%s)"
./scripts/run-local-net.sh stop
```

Each run derives a unique **alphanumeric** account namespace from the run id (stable hash when the id is not already short alphanumerics) so Login’s 3–16 account rule holds and characters stay fresh per run. The scenario **seed** fixes bot-side `Random` only; server RNG and timing remain nondeterministic, so repro commands are **best effort**.

Reports never include passwords, tokens, or handoff secrets.

## CI

- `Fineage.QaBots.Tests` runs in the fast unit matrix on every `dev` PR.
- `qa-smoke` runs `scripts/ci-qa-smoke.sh` (**smoke-1b** → **smoke-2a-mini** → **smoke-2c-mini** → **smoke-2b-party-mini** → **smoke-2b-clan-mini** by default; ≤6 minutes target). Login/Zone logs are scanned (`QaServerLogGate`) on full message bodies from `message="…"` (not truncated templates). Any distinct `Error` fails unless every substring in a `QaServerLogGate.AllowlistedErrors` entry matches (**#918** geo only — see `docs/qa/phase-2a-evidence.md`; zone-type gaps #1580–#1585 fixed on dev per #1603). Failures list all unallowlisted messages. `Fineage.QaBots.Runner scan-server-logs` prints distinct errors for CI diagnostics. Load-test **combat** stays off; **CI exports `FINEAGE_ZONE_LOADTEST_TELEPORT=1`** for the runner and zone so **2b** co-spawn and **smoke-2c** grocer relocate (`requireLoadtestSpawnRelocate`) validate and work. Load-test bots send **`Appearing`** after enter/spawn teleports (#1598 `ClientTeleportPending`). Manual 1b/2a runs must not set teleport unless running 2b/2c relocate scenarios.
- `qa-soak-50` also sets `FINEAGE_ZONE_LOADTEST_TELEPORT=1` and validates spawn placement after enter.
- Set `FINEAGE_QA_SKIP_2A_MINI=1`, `FINEAGE_QA_SKIP_2C_MINI=1`, or `FINEAGE_QA_SKIP_2B_MINI=1` to skip those legs.
- CI sets `FINEAGE_STARTING_ADENA=10000` so **smoke-2c** can buy soulshot stacks (Mobius retail create defaults to 0 adena in `starter-kits.json`).
- **smoke-2c** starts at the Talking Island grocer (`requireLoadtestSpawnRelocate`), buys soulshots, then `qa_loadtest_relocate` to the gremlin lane (no multi-minute walk). Each step is bounded by `commandTimeoutSeconds`; the scenario wall clock is `min(steps×timeout+45s, durationSeconds)`.
- **q101-full** is local/nightly only: `FINEAGE_STARTING_LEVEL=1` and `tools/Fineage.QaBots/Scenarios/q101-full.yaml` (long run).

Q101 expected rewards/ids are in `tools/Fineage.QaBots/Oracle/Q101QuestOracle.cs` (Mobius/gen + game tests). Pinned `ref/acis-382-stable` ships npc/skill XML only (no quest datapack).