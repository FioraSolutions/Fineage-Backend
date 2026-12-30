# Phase 2a QA evidence (PR #1579)

Recorded on the Cloud Agent VM with CI-equivalent env: `scripts/ci-start-postgres-tls.sh`, `FINEAGE_GEODATA_REQUIRED=0`, `FINEAGE_TRAINER_SP_LEARN=0`, `FINEAGE_STARTING_LEVEL=10`, `scripts/ci-qa-smoke.sh` (smoke-1b + smoke-2a-mini).

## Distinct Login/Zone startup Errors (full message bodies)

Collected via post-smoke `Fineage.QaBots.Runner scan-server-logs` / `QaServerLogGate` (lists every distinct message; unallowlisted messages fail the run):

| Message pattern (representative) | GitHub issue | Allowlist (all substrings required) |
|----------------------------------|--------------|-------------------------------------|
| `[geo] missing required region file(s): …` | [#918](https://github.com/FioraSolutions/Fineage-Backend/issues/918) | `[geo] missing required region file(s):` |

Zone boot issues [#1580](https://github.com/FioraSolutions/Fineage-Backend/issues/1580)–[#1585](https://github.com/FioraSolutions/Fineage-Backend/issues/1585) are addressed by trimming post–Interlude C6 rows from `data/zone-types.json` and aligning optional-stat validation with pinned aCis 382; those patterns are **not** allowlisted (they fail the gate if they reappear).

Non-game `level=Error` lines without a bracketed Fineage message (e.g. bare .NET stack frames) are ignored by the gate. Unknown bracketed Error messages still fail; failure output enumerates **all** distinct unallowlisted bodies.

## Deliberate failure proof (no live server)

- `SkillVerificationProofTests.Skill_with_no_effect_surfaces_in_failed_qa_report`
- `SkillVerificationProofTests.Skill_with_wrong_reuse_gate_surfaces_in_failed_qa_report`

## Smoke runs (local)

| Check | Result |
|-------|--------|
| `./scripts/ci-qa-smoke.sh` (smoke-1b + smoke-2a-mini + log gate) | **pass**, ~137s wall |
| `./scripts/qa-2a-mini-streak.sh 10` | **10/10 pass**, ~200s wall |
| `dotnet test tests/Fineage.QaBots.Tests` (fast categories) | **39/39 pass** |
| PR scope | **no** `src/` Login/Zone/protocol changes |

`qa-smoke` target: total ≤ 6 minutes (local run well under).