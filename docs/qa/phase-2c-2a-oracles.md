# Phase 2c-2a — aCis oracles & QA SDK extensions

**Refs #1565** (catalogs + oracles only; grind/travel/scenario brain lands in **2c-2b**).

## Scope (tools / tests / docs only)

| Component | Role |
|-----------|------|
| `AcisNpcRewardOracle` | Solo kill XP/SP from aCis npc XML + `PinnedAcisKillRewardFormulas` (level-gap penalty, rates) |
| `AcisPartyXpOracle` | Party kill XP pool from pinned `Party.java` `BONUS_EXP_SP` + `PinnedAcisKillRewardFormulas` |
| `AcisLevelExpOracle` | aCis `Experience.LEVEL` + `L2PcInstance.deathPenalty` bar loss |
| `HuntingGroundCatalog` | Curated level bands; invariants vs aCis templates + Fineage spawn deployment |
| `GatekeeperRoutes` | `GatekeeperDirectory` NORMAL rows vs `ref/.../teleportLocations.xml` (coords + adena) |
| `AcisShopPriceOracle` | `ref/.../buyLists.xml` for shots & basic supplies |
| `QaActionChannel.{Travel,Economy,Shots}.cs` | Gatekeeper travel, merchant buy + ledger, auto soulshot |

## aCis pin

Vendored under `ref/acis-382-stable/data/xml/`:

- `npcs/` (existing), `teleportLocations.xml`, `buyLists.xml`
- Kill/death math pinned from aCis `L2Attackable.calculateExpAndSp` / `L2PcInstance.deathPenalty` (not Fineage `data/`).

## CI

`tests/Fineage.QaBots.Tests` — oracle unit tests + fault-injection on XP mismatch. `Fineage.LoadTest.Tests` unchanged (fast filter on dev PRs).