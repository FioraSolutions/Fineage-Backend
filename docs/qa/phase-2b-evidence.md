# Phase 2b QA evidence (party + clan)

Tools-only PR; **no `src/`** Login/Zone/protocol changes.

## Local runs (Cloud Agent, CI-equivalent env)

| Check | Result |
|-------|--------|
| `Fineage.QaBots.Tests` (fast filter) | **43/43** pass |
| `smoke-2b-party-mini` | **Fails** `party_xp_mismatch`: bot0 **+29** exp vs aCis oracle **+16** each (gremlin 18342, two L10 members in party, both in range). Solo-kill amount (+29) ⇒ Fineage did not apply Mobius party split on live Net invite flow — **server follow-up required** (do not soften oracle). |
| `smoke-2b-clan-mini` | Re-run after unique clan names + stale-reject fix (pending green in CI). |
| `qa-2b-mini-streak.sh 10` | Blocked on party XP parity above until server fix lands. |

## Deliberate failure proofs

- `PartyClanProofTests` — killer-only XP (`party_xp_mismatch`) and clan member lost after relog wording.
- `AcisPartyXpOracleTests` — two-member L10 gremlin share = **16** each (Mobius `Party.distributeXpAndSp`).

## aCis / Fineage discrepancy (party XP)

Observed on `dev` head with real `PartyInvite` / `PartyAnswer` (not `FormQuestParty` test hook): equal-level party kill grants full template exp to the killer (**29**), not the pinned aCis/Mobius pool (**16** per member at L10). QA bots correctly fail with `party_xp_mismatch` until Zone matches `KillRewardFormula` + `SharePartyKill` on the invite-formed party path.

## Nightly #1568

`scripts/qa-nightly-clan-zone-restart.sh` runs `nightly-clan-zone-restart-phase1.yaml` (create, invite, member relog) → zone process restart → `phase2` (dissolve, offline member relog, `clan_assert_no_clan`).

## CI smoke

`scripts/ci-qa-smoke.sh`: smoke-1b → smoke-2a-mini → smoke-2b-party-mini → smoke-2b-clan-mini (set `FINEAGE_QA_SKIP_2B_MINI=1` to skip 2b only). Log gate unchanged (#918, #1580, #1582–#1585).

Refs #1565.