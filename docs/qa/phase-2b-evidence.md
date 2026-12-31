# Phase 2b QA evidence (party + clan)

Tools-only PR; **no `src/`** Login/Zone/protocol changes.

## Unit / proof tests

| Check | Result |
|-------|--------|
| `Fineage.QaBots.Tests` (fast filter) | **47/47** pass (incl. `QaServerValidatorTests`) |
| `Fineage.LoadTest.Tests` `LogScanner*` | **6/6** pass |
| `PartyClanProofTests` / `AcisPartyXpOracleTests` | pass (deliberate mismatch strings) |

## Local smoke (2026-12-30, `FINEAGE_ZONE_LOADTEST_TELEPORT=1` for 2b scenarios)

| Scenario | Result | Notes |
|----------|--------|--------|
| `smoke-2b-clan-mini` | **Pass** | Co-spawn via `requireLoadtestSpawnRelocate`; join penalty on **reinvite** (`clan_join_penalty`) |
| `scripts/qa-2b-clan-mini-streak.sh 10` | **10/10 pass** | 2026-12-30, head after CI teleport validator fix (`local-logs/qa/clan-streak-10.log`) |
| `smoke-2b-party-mini` | **Pass** (steps) | After **#1595** merged to `dev` (2026-12-30): aCis party XP oracle passes; `Anomalies` empty |
| `scripts/qa-2b-mini-streak.sh 10` | **10/10 pass** | Post-#1595 merge (`local-logs/qa/party-streak-10-post-1595.log`) |

## Mechanism notes

- **Clan AOI:** `PartyInvite` does not require `VisibleTo`; `ClanInvite` does. 2b YAML sets `requireLoadtestSpawnRelocate: true`; `ci-qa-smoke.sh` exports `FINEAGE_ZONE_LOADTEST_TELEPORT=1` (retail progression only; no combat teleport).
- **Move rejects:** `MoveToAsync` scopes `Reject` to frames after move start (avoids stale `clan_leader_leave`).
- **Pledge packets:** `ClanCreate` / `ClanLeave` confirm on `PledgeStatus` / `PledgeMemberList`, not only `UserInfo.ClanId`.
- **Join penalty (aCis):** After member leave, **leader reinvite** is refused with `clan_join_penalty` (not `clan_create_penalty` on founding a new clan).

## aCis party XP discrepancy

Live `PartyInvite` / `PartyAnswer` path grants solo template exp to the killer; Mobius `Party.distributeXpAndSp` oracle expects split share. QA keeps strict oracle; fix tracked in **#1595**.

## CI

`scripts/ci-qa-smoke.sh`: smoke-1b → smoke-2a-mini → smoke-2b-party-mini → smoke-2b-clan-mini (`FINEAGE_QA_SKIP_2B_MINI=1` opt-out). **#1595** landed in `dev`; party oracle and `qa-2b-mini-streak.sh 10` green locally. Full `ci-qa-smoke` with server log gate may still fail on unrelated zone movement Error lines until allowlisted. (or later steps if mobs/targets flake in CI).

CI `35ac5cc1`: 1b + 2a + **clan pass**; party failed `invite_expire` / `party_waiting` (fixed in `eafd4437`).

CI `eafd4437`: invite chain OK; party failed `far_no_xp` because bot 1 (moved away) had no hunt mob in AOI — steps `far_no_xp` / `leaver_no_share` now use bot 0 kill + `verify_peer_no_xp` on bot 1; party kills poll for respawn like `fight` and bump `ProgressCounter`. because `PartyAnswerAsync` returned on decline before the server cleared the inviter’s pending ask. Retries on `party_waiting` + ~450 ms settle after decline sent.

CI commit `b1fdf1ee` / `5096ea56` failed **before** 2b: `smoke-2a-mini` tripped `InventoryPersistenceInvariant` on three-bot parallel steps. **Root cause:** one shared `InventoryPersistenceInvariant` reused a single baseline across bots (bot 1’s adena compared to bot 0’s baseline). Fixed per-bot baseline tracking (`InventoryPersistenceInvariantTests`). Coordinator also notes the ledger at every step start.

Log gate allowlist: **#918** only (#1580–#1585 removed after #1603 on dev).

## Nightly #1568

`scripts/qa-nightly-clan-zone-restart.sh` + phase1/phase2 YAML (`requireLoadtestSpawnRelocate`).

Refs #1565.