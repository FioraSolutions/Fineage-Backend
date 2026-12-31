# Phase 2c-2b — grind/travel/economy scenario brain

**Refs #1565** (behaviors + scenarios on top of **2c-2a** oracles/SDK; no `src/` changes).

## Scope

| Component | Role |
|-----------|------|
| `HuntingGroundSelector` | Data-only pick of `HuntingGroundCatalog` band by player level (or explicit `huntingGroundId`) |
| `assert_acis_kill_reward` | Solo kill + live XP/SP delta vs `AcisNpcRewardOracle` (`FINEAGE_RATE_XP` / `FINEAGE_RATE_SP`) |
| `grind_hunting_ground` | Fight catalog mobs until `targetLevel` or scenario duration |
| `buy_merchant_supply` | `BuyFromMerchantAsync` + aCis `buyLists.xml` adena check |
| `verify_soulshot` | Auto-shot enable + stack decrease on kill |
| `gatekeeper_travel` | `GatekeeperTravelAsync` + aCis coords/fee oracle; refuses when coords unverified; adena delta checked |
| `BotObservationLog` self `Exp`/`Sp` | Tracks owner vitals for reward asserts (UserInfo + StatusUpdate) |

## Scenarios

| YAML | Use |
|------|-----|
| `smoke-2c-mini.yaml` | CI after **2a-mini** (1 bot **L10**): `requireLoadtestSpawnRelocate` at TI grocer (**`FINEAGE_ZONE_LOADTEST_TELEPORT=1`** in CI), buy, one hop-walk to gremlins, kill oracle (**13/0** vs L1 gremlin), soulshot verify |
| `grind-2c-ti.yaml` | Local/nightly L1→6 on `ti_gremlins` |

Gatekeeper travel is **not** in CI smoke: Mobius-transcribed `teleports.json` can diverge from aCis coords (see `GatekeeperRoutesTests`). Use `gatekeeper_travel` in local scenarios once datapack rows align.

## CI

`scripts/ci-qa-smoke.sh` runs **smoke-2c-mini** after **smoke-2a-mini** unless `FINEAGE_QA_SKIP_2C_MINI=1`. Total target still ≤ 6 minutes wall on `dev` PRs.

## aCis parity

All expected rewards/fees/prices come from `ref/acis-382-stable` via the **2c-2a** oracle layer — not Fineage `data/` alone. Kill XP/SP level-gap penalty is enforced in zone code (**#1609** / PR **#1610** on `dev`).