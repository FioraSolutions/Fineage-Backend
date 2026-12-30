# Phase 2a QA evidence (PR #1579)

Recorded on the Cloud Agent VM with CI-equivalent env: `scripts/ci-start-postgres-tls.sh`, `FINEAGE_GEODATA_REQUIRED=0`, `FINEAGE_TRAINER_SP_LEARN=0`, `FINEAGE_STARTING_LEVEL=10`, `scripts/ci-qa-smoke.sh` (smoke-1b + smoke-2a-mini).

## Distinct Login/Zone startup Errors (full message bodies)

Collected via post-smoke `Fineage.QaBots.Runner scan-server-logs` / `QaServerLogGate` (lists every distinct message; unallowlisted messages fail the run):

| Message pattern (representative) | GitHub issue | Allowlist (all substrings required) |
|----------------------------------|--------------|-------------------------------------|
| `[geo] missing required region file(s): …` | [#918](https://github.com/FioraSolutions/Fineage-Backend/issues/918) | `[geo] missing required region file(s):` |
| `[zone] EffectZone '…' missing skillIdLvl — effects not applied` | [#1580](https://github.com/FioraSolutions/Fineage-Backend/issues/1580) | `[zone] EffectZone` + `missing skillIdLvl — effects not applied` |
| `[zone] BossZone '…' missing oustX/oustY/oustZ` | [#1582](https://github.com/FioraSolutions/Fineage-Backend/issues/1582) | `[zone] BossZone` + `missing oustX/oustY/oustZ` |
| `[zone] EffectZone '…' targetClass '…' is not applied` | [#1583](https://github.com/FioraSolutions/Fineage-Backend/issues/1583) | `[zone] EffectZone` + `targetClass` + `is not applied` |
| `[zone] NoRestartZone '…' missing restartTime` | [#1584](https://github.com/FioraSolutions/Fineage-Backend/issues/1584) | `[zone] NoRestartZone` + `missing restartTime` |
| `[zone] TownZone '…' missing taxById` | [#1585](https://github.com/FioraSolutions/Fineage-Backend/issues/1585) | `[zone] TownZone` + `missing taxById` |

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