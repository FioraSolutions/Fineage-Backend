# Test-only hooks in production code — audit (#1225)

A **test-only hook** is a member of `src/` whose name declares that it exists for tests: `*ForTest` or
`*ForTests` — methods, properties, fields, constructors. This file is generated from the same scan as the
guard: `python3 scripts/check-for-tests-hooks.py --write-doc`; `--check`
(`.github/workflows/for-tests-hooks.yml`) fails when a new one appears. The count may only go down.

A hook is not a category of its own. It is the visible end of a **missing seam** — no clock, no random
source, no persistence port — or of a test reaching into world internals instead of using the entry a
client uses. So the inventory is grouped by the seam that removes them, and each removal batch below is
one PR per seam, not one PR per hook.

## Counts

| measure | value |
|---|---|
| declarations `*ForTest` / `*ForTests` in `src/` | **233** |
| distinct hooks (file + name) | **230** |
| frozen in `docs/audit/for-tests-hooks.baseline.txt` | **230** |
| referenced by at least one test or tool | 229 |
| referenced by nothing (dead) | 1 |
| reachable from production code (`dangerous`) | 18 |
| test seams **without** `ForTest` in the name (below) | 14 |

The issue estimated ~106. A plain `rg ForTests src/` returns 104 **lines**, which misses every singular
`ForTest` hook, every overload and the field/property forms — that is why the numbers differ. The
declaration count above is the real number, and the baseline freezes it.

Of the 230, 18 are already on the production path (batch 1), 1 are dead (batch 0), and the remaining 211 are
reached only from `tests/` and `tools/`.

There was no baseline to compare against before this PR (`rg ForTests scripts/ .github/ tools/` finds
nothing), so there was no existing guard: this was the first one and it started at the then-current number.

## Shunts — what a hook stands in for

| shunt | hooks | what it substitutes | how the seam removes it |
|---|---|---|---|
| `dangerous` — changes production behaviour | 18 | the hook is read or invoked by production code, not only by a test | move observability to the real port (log, metric, wire) and mutation to the real command path |
| `time` — time | 32 | the production clock or one simulation step: it substitutes «now», or runs a tick by hand | `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks |
| `random` — randomness | 0 | a roll: crit, drop, skill success | the seam already exists: `IRegionRandom` / `SeededRegionRandom` (`src/Fineage.Zone/Simulation/RegionRandom.cs`) is seeded per (world seed, purpose, region), so thread it into the rolling subsystem instead of a settable field |
| `persistence` — disk / durability | 23 | persistence: the snapshot worker, the durable economy commit, file writes | one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks |
| `network` — network observation | 15 | fan-out and audience: who received a packet, what entered a frame | assert on the packets the fake `NetBridge` already records, instead of reading world indexes |
| `combat` — combat pipeline | 50 | damage, kills, swings, casts: a test-injected shortcut into the combat pipeline | drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that |
| `fixture` — world fixture | 22 | state setup: spawn, placement, party, stats — what a player or the spawn system does in production | no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` |
| `state` — domain state | 70 | reading or forcing domain internals: a collection, a state machine, a stored value (clan, hall, siege, pets, fishing, telemetry, the enter sequence) | go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour |

Removal tag in the tables: **(a)** a real public API/port already exists; **(b)** a shared seam is needed
(`IZoneTime`/`IRegionRandom`/a persistence worker, one interface for the whole group); **(c)** the test checks
internals and must be rewritten against observable behaviour. Size: **S** one call site and an existing
seam, **M** a seam this subsystem lacks, **L** a new port plus many tests or a behaviour rewrite.

## Test seams that are not named `ForTest`

The issue also asked for test-only `internal`/`public` members that reach tests through `InternalsVisibleTo`
without saying so in the name. They are audited here but **not frozen**, because neither detector can key on a
stable identifier: the first one reads a docstring, the second infers «only tests write it», and both change
without a hook appearing. Naming them consistently is batch 1b of the plan — after that the same ratchet can
cover them.

### Declared as a test seam in the docstring, with no shipping caller

| member | file:line | what the docstring says |
|---|---|---|
| `ContainsPlaintext` | `src/Fineage.Agent.Identity/MemoryAgentIdentityStore.cs:195` | <summary>Test hook: reports whether a plaintext secret was retained in memory.</summary> |
| `SetComplexBlock` | `src/Fineage.Zone/Geo/GeoEngine.Region.cs:30` | <summary>Test hook: overwrite one block as complex with given per-cell (height, nswe).</summary> |
| `AppendPeerSpawns` | `src/Fineage.Zone/Net/NetEnterSpawnRecord.cs:13` | Canonical enter spawn frame ordering for tests and handlers. Presence spawns follow known entity order; peer |
| `RunAbnormalTickAsync` | `src/Fineage.Zone/World/ZoneWorldAbnormals.Tick.cs:131` | <summary>Test hook: run one abnormal expiry pass and fan-out clears.</summary> |
| `TryAcceptPetitionAsync` | `src/Fineage.Zone/World/ZoneWorldPetitions.cs:113` | <summary>GM accepts a pending petition into consultation (admin / test seam).</summary> |
| `AdvanceSevenSignsAsync` | `src/Fineage.Zone/World/ZoneWorldSevenSigns.cs:32` | <summary>Admin and test hook: runs the Seven Signs actor now; true when the period moved on.</summary> |
| `DischargeSoulshot` | `src/Fineage.Zone/World/ZoneWorldShots.cs:232` | <summary>Test seam: fire the soulshot charge as a swing would, then run the auto recharge.</summary> |

### Settable state members that only tests assign

Production never writes these; a test assigns them directly. Some are legitimate configuration whose
production value comes from a default initializer or an env var — those only need the setter closed. The
rest are the same kind of seam as a `*ForTests` setter, just without the name.

| member | file:line | written by |
|---|---|---|
| `TransferDamageToObjectId` | `src/Fineage.Zone/World/ZoneEntity.Members.Combat.cs:60` | `IncomingDamageTests.cs:235`, `IncomingDamageTests.cs:262` |
| `TestCombatFuncs` | `src/Fineage.Zone/World/ZoneEntity.Members.Combat.cs:63` | `IncomingDamageTests.cs:195`, `IncomingDamageTests.cs:211` |
| `EconomyReplyCarryBudget` | `src/Fineage.Zone/World/ZoneWorldEconomyCarry.cs:20` | `EconomyReplyCarryTests.cs:55` |
| `FishingTable` | `src/Fineage.Zone/World/ZoneWorldFishing.cs:56` | `NetFishingTests.cs:60` |
| `EnterChainBudget` | `src/Fineage.Zone/World/ZoneWorldLogoutChain.cs:23` | `RelogChainsAfterLogoutSaveTests.cs:58` |
| `TrainerSpLearn` | `src/Fineage.Zone/World/ZoneWorldSkills.cs:32` | `NetAcquireSkillTests.cs:22`, `TestHostDefaults.cs:8` |
| `SubclassRequireQuests` | `src/Fineage.Zone/World/ZoneWorldSubclass.cs:52` | `NetSubclassTests.cs:189` |

## First: hooks that change production behaviour

These are read or invoked by `src/` itself — every start, every melee hit, every rendered page, every
atomic write. They change what production does (unbounded memory growth, a static callback in the
durability path, a **public** mutator any assembly can call), so they go first; every other batch is
cosmetic next to them.

| hook | file:line | production use | what it changes | how to remove | S/M/L |
|---|---|---|---|---|---|
| `BeforeReplaceForTests` | `src/Fineage.Game/Persistence/AtomicJsonFile.cs:59` | `src/Fineage.Game/Persistence/AtomicJsonFile.cs:311` | static callback fired inside `AtomicJsonFile` **on every atomic write**; it is a global that also serialises writers, so a test that sets it affects any other world in the process | (b) static callback in the write path → a file-write port (`ITempFileHook` or an `AtomicFile` strategy) passed to the writer, not a process-wide static | M |
| `BeforeDirectorySyncForTests` | `src/Fineage.Game/Persistence/AtomicJsonFile.cs:62` | `src/Fineage.Game/Persistence/AtomicJsonFile.cs:314` | same static callback in the fsync path — a global in the durability sequence | (b) same static callback in the fsync path → the same port | M |
| `TryMarkOwnedForTest` | `src/Fineage.Zone/CursedWeapons/CursedWeaponsManager.cs:152` | — | **public** method that activates a cursed weapon on a player with a caller-chosen owner and expiry — no drop, no roll, no privilege check | (a) `public` mutator → the real activation path (`TryActivate` from a drop roll or the admin command) | M |
| `ClearForTest` | `src/Fineage.Zone/CursedWeapons/CursedWeaponsManager.cs:165` | — | **public** method that resets every cursed weapon runtime in the process | (c) `public` reset of every cursed-weapon runtime → each test builds its own manager | M |
| `PathForTests` | `src/Fineage.Zone/Punishment/GmAuditLog.cs:72` | `src/Fineage.Zone/World/ZoneWorldAdmin.Audit.cs:105` | the admin-audit **error** log prints it, so the audit sink's path is part of production output | (a) rename to `Path`: production prints it in the audit error log | M |
| `ForcePeriodForTests` | `src/Fineage.Zone/SevenSigns/SevenSignsEngine.TestHooks.cs:6` | — | sets the Seven Signs period directly, skipping the seal cycle — any assembly can call it | (a) the period comes from `ISevenSignsStore`; seed a store snapshot instead | M |
| `PauseForTests` | `src/Fineage.Zone/World/CharacterPersistWorker.cs:206` | — | **public** method that stops the character-snapshot worker, i.e. stops persisting online players | (b) worker port `IPersistWorker.Pause` | M |
| `ResumeForTests` | `src/Fineage.Zone/World/CharacterPersistWorker.cs:208` | — | **public** counterpart that restarts it | (b) worker port `IPersistWorker.Resume` | M |
| `HoldWorkerBeforeReadForTest` | `src/Fineage.Zone/World/FanoutDispatcher.cs:75` | `src/Fineage.Zone/World/FanoutDispatcher.cs:461` | `FanoutDispatcher` waits on this event **inside its worker loop** | (b) test-only field read inside the dispatcher loop → an injected batch scheduler/backpressure policy | M |
| `BatchDelayForTest` | `src/Fineage.Zone/World/FanoutDispatcher.cs:78` | `src/Fineage.Zone/World/FanoutDispatcher.cs:470`, `src/Fineage.Zone/World/FanoutDispatcher.cs:471` | `FanoutDispatcher` sleeps this long per batch inside its worker loop | (b) test-only field read inside the dispatcher loop → the same scheduler port | M |
| `PlayersForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:220` | `src/Fineage.Zone/World/EconomyWorldReconciler.cs:38` | read by `EconomyWorldReconciler` | (c) `EconomyWorldReconciler` is only called from tests — move it to the test project | M |
| `RefreshKnownSkillsForTest` | `src/Fineage.Zone/World/ZoneWorld.More.cs:87` | `src/Fineage.Zone/World/ZoneWorldLoadTestEconomy.cs:44` | the load-test economy provisioning (`ZoneWorldLoadTestEconomy`) calls it | (a) rename to `RefreshKnownSkills`; the load-test provisioning already calls it | L |
| `InSiegeZoneForTests` | `src/Fineage.Zone/World/ZoneWorld.SkillCastConditions.cs:110` | `src/Fineage.Zone/World/ZoneWorld.SkillCastConditions.cs:182` | the production answer of `SkillCastConditionContext.InSiegeZone` — every siege skill check goes through a method named for tests | (a) rename to `InSiegeZone`; its only caller is `SkillCastConditionContext` | M |
| `MeleeHitAppliedForTest` | `src/Fineage.Zone/World/ZoneWorldAttack.cs:30` | `src/Fineage.Zone/World/ZoneWorldCombat.Melee.cs:47` | invoked on **every melee hit applied**, so the combat path must ask the hook every swing | (a) `CombatTrace.Write("combat.hit", …)` already emits every applied swing | L |
| `LastDeathDropNpcIdForTest` | `src/Fineage.Zone/World/ZoneWorldCombat.Melee.cs:314` | `src/Fineage.Zone/World/ZoneWorldCombat.Melee.cs:235` | written by the death-drop path on every kill | (a) assert on the ground item the drop path creates, not on the last npc id | M |
| `BeforeEconomyReplyReleaseForTests` | `src/Fineage.Zone/World/ZoneWorldEconomyCarry.cs:28` | `src/Fineage.Zone/World/ZoneWorldSimulation.cs:203` | the economy reply path invokes it before releasing a reservation | (b) the reservation release waits on the persist port; inject a port that signals when the batch is durable | M |
| `LedgerForTests` | `src/Fineage.Zone/World/ZoneWorldLedger.cs:24` | `src/Fineage.Zone/World/EconomyWorldReconciler.cs:13`, `src/Fineage.Zone/World/EconomyWorldReconciler.cs:14`, `src/Fineage.Zone/World/EconomyWorldReconciler.cs:43` | read by `EconomyWorldReconciler` | (c) `EconomyWorldReconciler` is only called from tests — move it to the test project | L |
| `LastLedgerInvariantMessageForTests` | `src/Fineage.Zone/World/ZoneWorldLedgerInvariants.cs:33` | — | written whenever a ledger invariant fails | (a) `ZoneLog.Error` and the reconciler violation already carry it | M |

## Dead hooks (no test, no shipping caller)

Nothing in `tests/`, `tools/` or shipping code references these. Deleting them is the cheapest batch and
shrinks the baseline immediately. «Only another hook calls it» still counts as dead: a chain of hooks that
only tests start is a hook chain, not production.

| hook | file:line | called from another hook |
|---|---|---|
| `WakeSignalCountForTest` | `src/Fineage.Zone/World/ZoneCommandIngress.cs:559` | `SubmissionWakeCountForTest` |

## Full inventory, grouped by shunt

`tests` is how many test/tool files name the hook (up to three listed).

### changes production behaviour (`dangerous`) — 18

**What they stand in for:** the hook is read or invoked by production code, not only by a test.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `BeforeReplaceForTests` | `src/Fineage.Game/Persistence/AtomicJsonFile.cs:59` | 1: `AtomicJsonFileTests.cs` | production behaviour | (b) static callback in the write path → a file-write port (`ITempFileHook` or an `AtomicFile` strategy) passed to the writer, not a process-wide static | M |
| `BeforeDirectorySyncForTests` | `src/Fineage.Game/Persistence/AtomicJsonFile.cs:62` | 1: `AtomicJsonFileTests.cs` | production behaviour | (b) same static callback in the fsync path → the same port | M |
| `TryMarkOwnedForTest` | `src/Fineage.Zone/CursedWeapons/CursedWeaponsManager.cs:152` | 1: `ClientHeavyParityTests.cs` | production behaviour | (a) `public` mutator → the real activation path (`TryActivate` from a drop roll or the admin command) | M |
| `ClearForTest` | `src/Fineage.Zone/CursedWeapons/CursedWeaponsManager.cs:165` | 1: `ClientHeavyParityTests.cs` | production behaviour | (c) `public` reset of every cursed-weapon runtime → each test builds its own manager | M |
| `PathForTests` | `src/Fineage.Zone/Punishment/GmAuditLog.cs:72` | — | production behaviour | (a) rename to `Path`: production prints it in the audit error log | M |
| `ForcePeriodForTests` | `src/Fineage.Zone/SevenSigns/SevenSignsEngine.TestHooks.cs:6` | 1: `MercTicketTests.cs` | production behaviour | (a) the period comes from `ISevenSignsStore`; seed a store snapshot instead | M |
| `PauseForTests` | `src/Fineage.Zone/World/CharacterPersistWorker.cs:206` | 1: `CharacterPersistWorkerTests.cs` | production behaviour | (b) worker port `IPersistWorker.Pause` | M |
| `ResumeForTests` | `src/Fineage.Zone/World/CharacterPersistWorker.cs:208` | 1: `CharacterPersistWorkerTests.cs` | production behaviour | (b) worker port `IPersistWorker.Resume` | M |
| `HoldWorkerBeforeReadForTest` | `src/Fineage.Zone/World/FanoutDispatcher.cs:75` | 1: `FanoutDispatcherBackpressureTests.cs` | production behaviour | (b) test-only field read inside the dispatcher loop → an injected batch scheduler/backpressure policy | M |
| `BatchDelayForTest` | `src/Fineage.Zone/World/FanoutDispatcher.cs:78` | 1: `FanoutDispatcherBackpressureTests.cs` | production behaviour | (b) test-only field read inside the dispatcher loop → the same scheduler port | M |
| `PlayersForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:220` | — | production behaviour | (c) `EconomyWorldReconciler` is only called from tests — move it to the test project | M |
| `RefreshKnownSkillsForTest` | `src/Fineage.Zone/World/ZoneWorld.More.cs:87` | 6: `AdminSetLevelSkillPruneTests.cs`, `NetCraftTests.cs`, `NetManufactureTests.cs` | production behaviour | (a) rename to `RefreshKnownSkills`; the load-test provisioning already calls it | L |
| `InSiegeZoneForTests` | `src/Fineage.Zone/World/ZoneWorld.SkillCastConditions.cs:110` | — | production behaviour | (a) rename to `InSiegeZone`; its only caller is `SkillCastConditionContext` | M |
| `MeleeHitAppliedForTest` | `src/Fineage.Zone/World/ZoneWorldAttack.cs:30` | 3: `MeleeCadenceTimingTests.cs`, `MissAggroAndBowHitTimingTests.cs`, `NpcShotChargeParityTests.cs` | production behaviour | (a) `CombatTrace.Write("combat.hit", …)` already emits every applied swing | L |
| `LastDeathDropNpcIdForTest` | `src/Fineage.Zone/World/ZoneWorldCombat.Melee.cs:314` | 1: `ZoneUnlockTests.cs` | production behaviour | (a) assert on the ground item the drop path creates, not on the last npc id | M |
| `BeforeEconomyReplyReleaseForTests` | `src/Fineage.Zone/World/ZoneWorldEconomyCarry.cs:28` | 1: `EconomyAckAfterDurableTests.cs` | production behaviour | (b) the reservation release waits on the persist port; inject a port that signals when the batch is durable | M |
| `LedgerForTests` | `src/Fineage.Zone/World/ZoneWorldLedger.cs:24` | 23: `CastleManorLedgerTests.cs`, `CharacterDeleteLedgerTests.cs`, `EconomyConcurrencyTests.cs` | production behaviour | (c) `EconomyWorldReconciler` is only called from tests — move it to the test project | L |
| `LastLedgerInvariantMessageForTests` | `src/Fineage.Zone/World/ZoneWorldLedgerInvariants.cs:33` | — | production behaviour | (a) `ZoneLog.Error` and the reconciler violation already carry it | M |

### time (`time`) — 32

**What they stand in for:** the production clock or one simulation step: it substitutes «now», or runs a tick by hand.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `PauseDrainerForTest` | `src/Fineage.Protocol/Telemetry/MetricsCollector.cs:310` | 1: `LockFreeTelemetryTests.cs` | time — the clock or one simulation step | (b) the metrics collector's drain loop → an injectable drainer/tick | S |
| `ClockForTest` | `src/Fineage.Zone/World/ZoneCommandIngress.cs:59` | 1: `ZoneCommandSchedulerTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `BankedApplyMsForTest` | `src/Fineage.Zone/World/ZoneCommandIngress.cs:570` | 1: `ZoneCommandSchedulerTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickDotDamageForTest` | `src/Fineage.Zone/World/ZoneWorldAbnormals.Tick.cs:128` | 1: `TargetDamagePipelineTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `RunCombatTimersUntilForTest` | `src/Fineage.Zone/World/ZoneWorldAttack.cs:215` | 4: `MeleeCadenceTimingTests.cs`, `MissAggroAndBowHitTimingTests.cs`, `NetMoveCancelsAttackTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | M |
| `AdvanceBossesForTests` | `src/Fineage.Zone/World/ZoneWorldBosses.cs:113` | 1: `ZoneBossScheduleTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickCubicsForTest` | `src/Fineage.Zone/World/ZoneWorldCubics.cs:582` | 1: `NetCubicTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickDoorAutoCloseForTests` | `src/Fineage.Zone/World/ZoneWorldDoors.cs:208` | 1: `LiveDoorTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `RunDuelTickForTest` | `src/Fineage.Zone/World/ZoneWorldDuels.cs:704` | 2: `NetDuelTests.cs`, `RegionParallelWorldTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickFishingForTests` | `src/Fineage.Zone/World/ZoneWorldFishing.cs:627` | 1: `NetFishingTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickLotteryForTests` | `src/Fineage.Zone/World/ZoneWorldLottery.cs:51` | 2: `NetLotteryTests.cs`, `ChainProbe.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickMammonForTests` | `src/Fineage.Zone/World/ZoneWorldMammon.cs:53` | 2: `NetMammonTests.cs`, `ChainProbe.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `ChangeManorModeForTests` | `src/Fineage.Zone/World/ZoneWorldManor.cs:679` | 2: `CastleManorLedgerTests.cs`, `NetManorTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickManorForTests` | `src/Fineage.Zone/World/ZoneWorldManor.cs:688` | 2: `NetManorTests.cs`, `ChainProbe.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `BumpNpcThinkForTests` | `src/Fineage.Zone/World/ZoneWorldNpcThink.cs:136` | 1: `ZoneNpcRegionSleepBehaviorTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `RunPartyTickForTest` | `src/Fineage.Zone/World/ZoneWorldParty.cs:203` | 1: `NetPartyStatusTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `RunTradeRangeTickForTest` | `src/Fineage.Zone/World/ZoneWorldParty.cs:214` | 1: `NetPartyStatusTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickPetFeedForTest` | `src/Fineage.Zone/World/ZoneWorldPets.cs:937` | 2: `GatheringLedgerTests.cs`, `NetPetTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickHallDecoEnterForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.AgitDeco.cs:95` | 1: `AgitDecoInfoTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickHallFunctionsForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.HallFunctions.cs:443` | 1: `HallFunctionTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `EndHallAuctionsForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Halls.cs:239` | 1: `NetPledgeTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickQuestSpawnsForTest` | `src/Fineage.Zone/World/ZoneWorldQuestSpawns.cs:283` | 2: `NetSagaTests.cs`, `RestorationAndSignetTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `DriveForTest` | `src/Fineage.Zone/World/ZoneWorldRegen.cs:47` | 4: `EconomyPersistWorkerTests.cs`, `EnterLoadClanPenaltyThreadTests.cs`, `NewbieTutorialZoneTests.cs` | time — the clock or one simulation step | (a) `_affinity.Drive()` is production already; expose one `Drive` | M |
| `TickRuleZonesForTest` | `src/Fineage.Zone/World/ZoneWorldRuleZones.cs:295` | 1: `ZoneTypeRegistryTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickSiegesForTests` | `src/Fineage.Zone/World/ZoneWorldSiege.Battle.cs:576` | 3: `MercTicketTests.cs`, `NetSiegeBattleTests.cs`, `ChainProbe.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | M |
| `TickSignetsForTest` | `src/Fineage.Zone/World/ZoneWorldSignets.cs:194` | 1: `RestorationAndSignetTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `StepSimulationRawForTests` | `src/Fineage.Zone/World/ZoneWorldSimulation.cs:77` | 6: `EconomyAckAfterDurableTests.cs`, `EconomyPersistWorkerTests.cs`, `EconomyReconcileTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | M |
| `RunStepForTest` | `src/Fineage.Zone/World/ZoneWorldSimulation.cs:90` | 23: `AgentCommandAdapterTests.cs`, `ClientSetTimeWireTests.cs`, `CursedWeaponDropTests.cs` | time — the clock or one simulation step | (a) the step exists as `StepSimulationRaw`; expose one `RunStep` and use it from `src/` | L |
| `AdvanceSpawnsForTests` | `src/Fineage.Zone/World/ZoneWorldSpawns.cs:173` | 8: `AdminShopTests.cs`, `DayNightSpawnTests.cs`, `DeathClearsAggroTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | M |
| `TickSummonsForTest` | `src/Fineage.Zone/World/ZoneWorldSummons.cs:820` | 2: `NetPetTests.cs`, `NetSummonTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickTradeRangeForTests` | `src/Fineage.Zone/World/ZoneWorldTrade.Members.cs:215` | 1: `TradeLifecycleTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |
| `TickQuestTimersForTest` | `src/Fineage.Zone/World/ZoneWorldTutorial.cs:244` | 1: `NewbieTutorialZoneTests.cs` | time — the clock or one simulation step | (a) `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks | S |

### disk / durability (`persistence`) — 23

**What they stand in for:** persistence: the snapshot worker, the durable economy commit, file writes.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `HasDeferredInventoryForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:176` | 2: `EconomyFaultInjectionTests.cs`, `ZoneConsistencyRegressionTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `FlushDirtyInventoriesForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:182` | 8: `CharacterDeleteLedgerTests.cs`, `EconomyCommitLockTests.cs`, `EconomyFaultInjectionTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | L |
| `CommitEconomyOffStepForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:185` | 1: `EconomyPersistWorkerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `StartCharacterSnapshotsForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:188` | 2: `CharacterPersistWorkerTests.cs`, `CharacterPresenceTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `PauseCharacterSnapshotsForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:190` | 2: `CharacterPersistWorkerTests.cs`, `CharacterPresenceTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `ResumeCharacterSnapshotsForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:192` | 2: `CharacterPersistWorkerTests.cs`, `CharacterPresenceTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `StopCharacterSnapshotsForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:194` | 2: `CharacterPersistWorkerTests.cs`, `CharacterPresenceTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `StartEconomyPersistForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:196` | 10: `EconomyAckAfterDurableTests.cs`, `EconomyCommitLockTests.cs`, `EconomyPersistWorkerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | L |
| `StopEconomyPersistForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:198` | 7: `EconomyAckAfterDurableTests.cs`, `EconomyCommitLockTests.cs`, `EconomyPersistWorkerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | L |
| `EconomyPersistWriterThreadForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:200` | 1: `EconomyPersistWorkerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `EconomyPersistPendingForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:202` | 1: `EconomyReconcileTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `DrainEconomyPersistForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:204` | 10: `CharacterDeleteLedgerTests.cs`, `EconomyCommitLockTests.cs`, `EconomyFaultInjectionTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | L |
| `EconomyPersistBlockingWaitForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:217` | 1: `EconomyPersistWorkerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `StageDeferredInventoryForTest` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:223` | 4: `EconomyCommitLockTests.cs`, `EconomyFaultInjectionTests.cs`, `EconomyPersistWorkerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | L |
| `IsEconomyInFlightForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Persist.cs:309` | 1: `EconomyAckAfterDurableTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `AbnormalSnapshotForTest` | `src/Fineage.Zone/World/ZoneWorldAbnormals.Tick.cs:152` | 1: `DebuffApplyMatrixTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `BorderSnapshotsForTests` | `src/Fineage.Zone/World/ZoneWorldBorders.cs:31` | 1: `RegionParallelWorldTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `EconomyReservationsForTests` | `src/Fineage.Zone/World/ZoneWorldEconomyCarry.cs:22` | 1: `EconomyReplyCarryTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `CommitEconomyAsLogoutForTests` | `src/Fineage.Zone/World/ZoneWorldEconomyCarry.cs:31` | 1: `EconomyAckAfterDurableTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `DrainCharacterDeletedOutboxForTests` | `src/Fineage.Zone/World/ZoneWorldGroundBoot.cs:185` | 1: `CharacterDeleteLedgerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `StageCharacterDeletedClosureForTests` | `src/Fineage.Zone/World/ZoneWorldGroundBoot.cs:219` | 1: `CharacterDeleteLedgerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |
| `NextItemObjectIdForTests` | `src/Fineage.Zone/World/ZoneWorldItemIds.cs:9` | 4: `FreightWarehouseTests.cs`, `ItemObjectIdAllocatorBootTests.cs`, `LedgerCheckBeforeMutateTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | L |
| `LedgerHoldingsForTests` | `src/Fineage.Zone/World/ZoneWorldLedger.cs:26` | 2: `GroundLedgerTests.cs`, `GroundStrictLedgerTests.cs` | DB/disk — persistence and durability | (b) one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks | M |

### network observation (`network`) — 15

**What they stand in for:** fan-out and audience: who received a packet, what entered a frame.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `WakeSignalCountForTest` | `src/Fineage.Zone/World/ZoneCommandIngress.cs:559` | — | network — who received what | (c) the observable is «a submission wakes the loop»: wait on the completion, do not count semaphore credits | S |
| `LegacyNetWatchersOfForTests` | `src/Fineage.Zone/World/ZoneWorld.Watchers.cs:258` | 1: `EntityWatcherIndexTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | S |
| `LegacyActorNetWatchersForTests` | `src/Fineage.Zone/World/ZoneWorld.Watchers.cs:275` | 1: `EntityWatcherIndexTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | S |
| `MovePlayerCoordsForTests` | `src/Fineage.Zone/World/ZoneWorld.Watchers.cs:295` | 4: `NetDeathBroadcastTests.cs`, `TargetDamagePipelineTests.cs`, `ZoneMicroRegionActivationTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | M |
| `TeleportPlayerForTests` | `src/Fineage.Zone/World/ZoneWorld.Watchers.cs:312` | 6: `EntityWatcherIndexTests.cs`, `ReturnHomeClearsAggroTests.cs`, `ZoneNpcRegionSleepBehaviorTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | M |
| `RefreshMovingKnownlistMidRunForTests` | `src/Fineage.Zone/World/ZoneWorld.Watchers.cs:333` | 1: `KnownlistReconcileBenchTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | S |
| `FanoutMoveSyncToNewWatchersForTests` | `src/Fineage.Zone/World/ZoneWorld.Watchers.cs:339` | 1: `ZoneConsistencyRegressionTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | S |
| `SubmissionWakeCountForTest` | `src/Fineage.Zone/World/ZoneWorldCommands.cs:29` | 1: `ZoneCommandIngressTests.cs` | network — who received what | (c) wraps the ingress hook; the observable is a woken submission | S |
| `RequestNpcGeoPathForTest` | `src/Fineage.Zone/World/ZoneWorldNpcPathfinding.cs:737` | 3: `ZoneNoRouteCacheTests.cs`, `ZonePathPriorityTests.cs`, `ZonePathfindStarvationTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | M |
| `RequestDelegationForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs:402` | 1: `NetPledgeTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | S |
| `RefusalsForTest` | `src/Fineage.Zone/World/ZoneWorldRefusals.cs:38` | 1: `ChainProbe.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | S |
| `ClearRefusalsForTest` | `src/Fineage.Zone/World/ZoneWorldRefusals.cs:47` | 1: `ChainProbe.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | S |
| `PendingRequestsForTest` | `src/Fineage.Zone/World/ZoneWorldRequests.cs:109` | 1: `RequestExpiryTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | S |
| `EnterAoiForTests` | `src/Fineage.Zone/World/ZoneWorldSkills.Effects.cs:146` | 3: `AreaSkillAoiCoverageTests.cs`, `AreaSkillScalingPerfTests.cs`, `SiegeFriendTruthTableTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | M |
| `FanoutNewNpcForTests` | `src/Fineage.Zone/World/ZoneWorldSpawns.cs:141` | 3: `EntityWatcherIndexTests.cs`, `WeddingTests.cs`, `ZoneTypeRegistryTests.cs` | network — who received what | (a) assert on the packets the fake `NetBridge` already records, instead of reading world indexes | M |

### combat pipeline (`combat`) — 50

**What they stand in for:** damage, kills, swings, casts: a test-injected shortcut into the combat pipeline.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `KillPlayerByNpcForTest` | `src/Fineage.Zone/World/ZoneWorld.More.cs:80` | 11: `BlessingEffectTests.cs`, `EnterBurstHpTests.cs`, `ForceSupportTargetTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | L |
| `DecreaseSkillsOnDelevelForTest` | `src/Fineage.Zone/World/ZoneWorld.More.cs:94` | 1: `ZoneDeathRulesTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `ApplyAbnormalFromSkillForTest` | `src/Fineage.Zone/World/ZoneWorldAbnormals.Tick.cs:139` | 13: `AdminShopTests.cs`, `BlessingEffectTests.cs`, `CancelAndManaBurnTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | L |
| `BroadcastBoatMoveForTests` | `src/Fineage.Zone/World/ZoneWorldBoats.cs:64` | 1: `NetBoatVehicleWireTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `AbortCastForTest` | `src/Fineage.Zone/World/ZoneWorldCastInterrupt.cs:60` | 2: `CastInterruptTests.cs`, `NetObserverParityTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `ResolvePendingHitForTest` | `src/Fineage.Zone/World/ZoneWorldCastInterrupt.cs:61` | 20: `BodyToMindAndSummonTests.cs`, `CastInterruptTests.cs`, `ChangePetNameTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | L |
| `RunDamageTriggersForTest` | `src/Fineage.Zone/World/ZoneWorldCastInterrupt.cs:64` | 1: `ZonePositionalCritAndMirageTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `HitPlayerForTest` | `src/Fineage.Zone/World/ZoneWorldCastInterrupt.cs:66` | 3: `AdminVerbTailTests.cs`, `CastInterruptTests.cs`, `DeferredEffectTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `TrySetClanSkillForTest` | `src/Fineage.Zone/World/ZoneWorldClan.Persist.cs:262` | 1: `ZoneClanSkillStatsTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `DamageNpcByForTest` | `src/Fineage.Zone/World/ZoneWorldCombat.Melee.cs:316` | 7: `DeathClearsAggroTests.cs`, `GuardTownAiTests.cs`, `KillRewardTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `NpcMeleeSwingForTest` | `src/Fineage.Zone/World/ZoneWorldCombat.Members.cs:80` | 1: `NpcShotChargeParityTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `NpcRechargeShotsForTest` | `src/Fineage.Zone/World/ZoneWorldCombat.Members.cs:83` | 1: `NpcShotChargeParityTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `NpcPDefForTest` | `src/Fineage.Zone/World/ZoneWorldCombat.More.cs:125` | 2: `BossCombatStatsTests.cs`, `ZoneCombatFormulaTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `CubicActionUsesMagicAtkForTests` | `src/Fineage.Zone/World/ZoneWorldCubics.cs:514` | 1: `NetCubicTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `SummonCubicForTest` | `src/Fineage.Zone/World/ZoneWorldCubics.cs:588` | 3: `NetCubicTests.cs`, `NetDuelTests.cs`, `NetOlympiadArenaTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `ApplyPlayerDeathForTest` | `src/Fineage.Zone/World/ZoneWorldDeath.cs:41` | 3: `AdminVerbTailTests.cs`, `NetDeathBroadcastTests.cs`, `TargetDamagePipelineTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `SkillDamagePlayerForTest` | `src/Fineage.Zone/World/ZoneWorldDuels.cs:719` | 2: `NetDuelTests.cs`, `RegionParallelWorldTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `CubicTargetForTest` | `src/Fineage.Zone/World/ZoneWorldDuels.cs:725` | 1: `NetDuelTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `DuelTargetRefusedForTest` | `src/Fineage.Zone/World/ZoneWorldDuels.cs:731` | 1: `NetDuelTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `DropDeathLootForTest` | `src/Fineage.Zone/World/ZoneWorldGround.cs:101` | 4: `AutoLootTests.cs`, `GroundLedgerTests.cs`, `ItemObjectIdAllocatorBootTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `EnqueueNpcPathfindForTest` | `src/Fineage.Zone/World/ZoneWorldNpcPathfinding.cs:710` | 2: `ZonePathPriorityTests.cs`, `ZonePathfindStarvationTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `ApproachTargetForTest` | `src/Fineage.Zone/World/ZoneWorldNpcPathfinding.cs:744` | 1: `ZoneNoRouteCacheTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `CastNpcSupportForTest` | `src/Fineage.Zone/World/ZoneWorldNpcSkills.Members.cs:294` | 2: `NetObserverParityTests.cs`, `ZoneNpcAiSupportTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `CastNpcSuicideForTest` | `src/Fineage.Zone/World/ZoneWorldNpcSkills.Members.cs:312` | 1: `ZoneNpcAiSupportTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `TryNpcLeaderBuffForTest` | `src/Fineage.Zone/World/ZoneWorldNpcSkills.cs:162` | 1: `MinionRaidBuffTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `OlympiadTargetRefusedForTest` | `src/Fineage.Zone/World/ZoneWorldOlympiad.Arena.cs:73` | 1: `NetOlympiadArenaTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `KillSummonForTest` | `src/Fineage.Zone/World/ZoneWorldPets.cs:955` | 1: `NetPetTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `PlayerAutoAttackableForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs:413` | 3: `NetDuelTests.cs`, `NetPledgeTests.cs`, `SiegeFriendTruthTableTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `ClanWarDeathExpShareForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Wars.cs:325` | 1: `NetClanWarParityTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `OnKillUpdatePvPKarmaForTest` | `src/Fineage.Zone/World/ZoneWorldPvp.cs:336` | 2: `NetPledgeTests.cs`, `ZonePvpKarmaTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `ApplyOwnedSkillSeeForTest` | `src/Fineage.Zone/World/ZoneWorldQuestSpawns.cs:277` | 1: `NetSagaTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `QuestKillEntityForTest` | `src/Fineage.Zone/World/ZoneWorldQuestSpawns.cs:290` | 2: `NetSagaTests.cs`, `NewbieTutorialZoneTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `QuestKillForTest` | `src/Fineage.Zone/World/ZoneWorldQuests.cs:246` | 2: `NetQuestKillTests.cs`, `NetSagaTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `GrantKillRewardForTest` | `src/Fineage.Zone/World/ZoneWorldQuests.cs:265` | 3: `KillRewardTests.cs`, `NetPetTests.cs`, `NetSummonTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `QuestAttackForTest` | `src/Fineage.Zone/World/ZoneWorldQuests.cs:288` | 2: `NetQuestKillTests.cs`, `NetSagaTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `LoadCastleDoorsForTests` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:653` | 1: `LiveDoorTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `SiegeHitForTests` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:664` | 2: `MercTicketTests.cs`, `NetSiegeBattleTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `CastleDoorForTests` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:670` | 2: `LiveDoorTests.cs`, `NetSiegeBattleTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `EnchantSkillForTest` | `src/Fineage.Zone/World/ZoneWorldSkillEnchant.cs:24` | 1: `NetSkillEnchantTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `HostileAffectTargetIdsForTest` | `src/Fineage.Zone/World/ZoneWorldSkills.Effects.cs:138` | 2: `AreaSkillAoiCoverageTests.cs`, `AreaSkillScalingPerfTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `WakeUpFromFakeDeathForTest` | `src/Fineage.Zone/World/ZoneWorldSkills.Toggle.cs:291` | 1: `ZoneToggleAndFakeDeathTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `SoulAbsorbForTest` | `src/Fineage.Zone/World/ZoneWorldSoulCrystals.cs:161` | 1: `NetQuestKillTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `SoulKillForTest` | `src/Fineage.Zone/World/ZoneWorldSoulCrystals.cs:168` | 1: `NetQuestKillTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `SpoilForTest` | `src/Fineage.Zone/World/ZoneWorldSpoil.Members.cs:184` | 1: `GatheringLedgerTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `AttackableForTest` | `src/Fineage.Zone/World/ZoneWorldSpoil.Members.cs:193` | 13: `CancelAndManaBurnTests.cs`, `CastInterruptTests.cs`, `DebuffApplyMatrixTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | L |
| `AttackablesForTest` | `src/Fineage.Zone/World/ZoneWorldSpoil.Members.cs:197` | 3: `MinionRaidBuffTests.cs`, `SpoilSweepSkillTests.cs`, `ZoneNpcAiSupportTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `KillForTest` | `src/Fineage.Zone/World/ZoneWorldSpoil.Members.cs:204` | 5: `CursedWeaponDropTests.cs`, `GatheringLedgerTests.cs`, `MercTicketTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | M |
| `ApplyTargetDamageForTest` | `src/Fineage.Zone/World/ZoneWorldTargetDamage.cs:199` | 2: `IncomingDamageTests.cs`, `TargetDamagePipelineTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `ApplySkillDamageToPlayerForTest` | `src/Fineage.Zone/World/ZoneWorldTargetDamage.cs:202` | 1: `TargetDamagePipelineTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `ReduceCpForTest` | `src/Fineage.Zone/World/ZoneWorldTargetDamage.cs:205` | 1: `TargetDamagePipelineTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |

### world fixture (`fixture`) — 22

**What they stand in for:** state setup: spawn, placement, party, stats — what a player or the spawn system does in production.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `ForTest` | `src/Fineage.Game/DeathRuleCatalog.cs:130` | 3: `BlessingEffectTests.cs`, `DirectHpWriteGuardTests.cs`, `ZoneDeathRulesTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |
| `ForTests` | `src/Fineage.Zone/RaidBossPoints/RaidBossPointsCatalog.cs:43` | 3: `HostPauseDetectorTests.cs`, `RaidBossPointsTests.cs`, `HostPauseDetector.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |
| `SetClanHallOwnerForTests` | `src/Fineage.Zone/World/ZoneWorldDoors.cs:185` | 4: `AgitDecoInfoTests.cs`, `HallEscapeTests.cs`, `HallFunctionTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |
| `SetFishModeForTests` | `src/Fineage.Zone/World/ZoneWorldFishing.cs:645` | 1: `NetFishingTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `PlaceGroundForTest` | `src/Fineage.Zone/World/ZoneWorldHerbs.cs:67` | 8: `CarryLimitTests.cs`, `EntityWatcherIndexTests.cs`, `GroundBootExpireTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |
| `SpawnFolkForTests` | `src/Fineage.Zone/World/ZoneWorldMammon.cs:39` | 9: `EntityWatcherIndexTests.cs`, `HeroWordsTests.cs`, `NetMammonTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |
| `SpawnMonsterForTests` | `src/Fineage.Zone/World/ZoneWorldManor.Sow.cs:218` | 12: `CursedWeaponDropTests.cs`, `EnterBurstGoldenTests.cs`, `EnterSpawnDeterminismTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | L |
| `SetPlayerHpForTest` | `src/Fineage.Zone/World/ZoneWorldParty.cs:194` | 1: `NetPartyStatusTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `AddPetExpForTest` | `src/Fineage.Zone/World/ZoneWorldPets.cs:946` | 1: `NetPetTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `SetHallWarehouseAdenaForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.HallFunctions.cs:470` | 1: `HallFunctionTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `AddClanWarehouseItemForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Halls.cs:267` | 3: `AgitDecoInfoTests.cs`, `HallFunctionTests.cs`, `NetPledgeTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |
| `SetMutualWarForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Wars.cs:331` | 3: `NetAllianceTests.cs`, `NetClanWarParityTests.cs`, `NetPledgeWireTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |
| `SetClanReputationForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.cs:211` | 2: `NetClanWarParityTests.cs`, `NetPledgeTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `SetClanLevelForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.cs:223` | 7: `NetAllianceTests.cs`, `NetClanWarParityTests.cs`, `NetCommandChannelTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |
| `JoinPartyForTest` | `src/Fineage.Zone/World/ZoneWorldQuests.cs:387` | 13: `GroundLedgerTests.cs`, `KillRewardTests.cs`, `NetChatChannelTests.cs` | world fixture — spawn/placement setup | (a) party formation goes through `JoinParty`; use it | L |
| `PlaceForTests` | `src/Fineage.Zone/World/ZoneWorldRegions.cs:34` | 13: `AgitDecoInfoTests.cs`, `AreaSkillAoiCoverageTests.cs`, `AreaSkillScalingPerfTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | L |
| `SpawnArtifactForTests` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:637` | 1: `NetSiegeBattleTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `SpawnedNpcsForTest` | `src/Fineage.Zone/World/ZoneWorldSignets.cs:201` | 1: `RestorationAndSignetTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `SpawnSignetForTest` | `src/Fineage.Zone/World/ZoneWorldSkills.RestorationAndSignet.cs:286` | 1: `RestorationAndSignetTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `AddElementSeedForTest` | `src/Fineage.Zone/World/ZoneWorldSkills.Seeds.cs:148` | 1: `ZoneMysticEffectTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `SpawnRespawnDueUnixMsForTests` | `src/Fineage.Zone/World/ZoneWorldSpawns.cs:184` | 1: `TimeModelTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |
| `SpawnServitorForTest` | `src/Fineage.Zone/World/ZoneWorldSummons.cs:826` | 4: `IncomingDamageTests.cs`, `KillRewardTests.cs`, `NetSummonTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | M |

### domain state (`state`) — 70

**What they stand in for:** reading or forcing domain internals: a collection, a state machine, a stored value (clan, hall, siege, pets, fishing, telemetry, the enter sequence).

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `TelemetryBacklogSlotsForTest` | `src/Fineage.Protocol/Telemetry/MetricsCollector.cs:321` | 1: `LockFreeTelemetryTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ResetForTest` | `src/Fineage.Zone/Combat/AttackState.cs:54` | 1: `NetBowArrowTests.cs` | internal state — forces a domain transition | (c) reset the state machine by constructing a fresh one in the test | M |
| `CommitEnterForTest` | `src/Fineage.Zone/Net/SessionLifecyclePacketHandler.Enter.cs:298` | 3: `ClientSetTimeWireTests.cs`, `EnterBurstGoldenTests.cs`, `EnterDeadBodyTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `TrySetPlayerLevelForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Views.cs:178` | 1: `NetSkillTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `NpcInfoByTemplateForTests` | `src/Fineage.Zone/World/ZoneWorld.Members.Views.cs:196` | 4: `NetSkillTests.cs`, `NpcTemplateSpawnTests.cs`, `SkillHitRowsOnLaunchedTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `CreateAllyForTest` | `src/Fineage.Zone/World/ZoneWorldAlly.cs:29` | 2: `NetAllianceTests.cs`, `RequestExpiryTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `BoatsForTests` | `src/Fineage.Zone/World/ZoneWorldBoats.cs:62` | 1: `NetBoatVehicleWireTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ReloadClansForTests` | `src/Fineage.Zone/World/ZoneWorldClan.cs:135` | 13: `AgitDecoInfoTests.cs`, `CastleManorLedgerTests.cs`, `HallEscapeTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `TryGetClanCreateExpiryForTests` | `src/Fineage.Zone/World/ZoneWorldClan.cs:159` | 1: `EnterLoadClanPenaltyThreadTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ProtectionBlessingRefusesForTest` | `src/Fineage.Zone/World/ZoneWorldCombat.cs:260` | 1: `BlessingEffectTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `WieldsCursedWeaponForTest` | `src/Fineage.Zone/World/ZoneWorldCursedWeapons.cs:23` | 2: `CursedWeaponDropTests.cs`, `CursedWeaponsTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `CursedWeaponsForTest` | `src/Fineage.Zone/World/ZoneWorldCursedWeapons.cs:25` | 1: `CursedWeaponDropTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ActivateCursedWeaponForTest` | `src/Fineage.Zone/World/ZoneWorldCursedWeapons.cs:27` | 1: `CursedWeaponsTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `GroundItemCountForTest` | `src/Fineage.Zone/World/ZoneWorldDeathDrop.cs:147` | 8: `AutoLootTests.cs`, `MercTicketTests.cs`, `NewbieTutorialZoneTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `FindGroundObjectIdForTest` | `src/Fineage.Zone/World/ZoneWorldDeathDrop.cs:154` | 2: `NewbieTutorialZoneTests.cs`, `ZoneGroundPartyLootTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `DuelCountForTest` | `src/Fineage.Zone/World/ZoneWorldDuels.cs:710` | 1: `NetDuelTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `FishingChampionshipForTest` | `src/Fineage.Zone/World/ZoneWorldFishingChampionship.cs:41` | 1: `FishingChampionshipTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `SocialListsForTests` | `src/Fineage.Zone/World/ZoneWorldFriends.cs:18` | 2: `NetChatChannelTests.cs`, `NetFriendTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ReleaseCrashedSessionLeasesForTests` | `src/Fineage.Zone/World/ZoneWorldGroundBoot.cs:213` | 1: `CharacterDeleteLedgerTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `RemoveGroundForTest` | `src/Fineage.Zone/World/ZoneWorldGroundLedger.cs:48` | 3: `EconomyReconcileTests.cs`, `GroundBootExpireTests.cs`, `GroundStrictLedgerTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `ExistsForTest` | `src/Fineage.Zone/World/ZoneWorldHerbs.cs:82` | 3: `CarryLimitTests.cs`, `HerbPickupTests.cs`, `NetPetTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `IsLogoutSavePendingForTests` | `src/Fineage.Zone/World/ZoneWorldLogoutChain.cs:63` | 1: `RelogChainsAfterLogoutSaveTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `LotoForTest` | `src/Fineage.Zone/World/ZoneWorldLottery.cs:58` | 4: `NetLotteryTests.cs`, `ScheduledPayoutLedgerTests.cs`, `WorldStateDurabilityTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `MammonMerchantForTests` | `src/Fineage.Zone/World/ZoneWorldMammon.cs:35` | 1: `NetMammonTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `MammonBlacksmithForTests` | `src/Fineage.Zone/World/ZoneWorldMammon.cs:36` | 1: `NetMammonTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `LeashResetForTest` | `src/Fineage.Zone/World/ZoneWorldNpcMovement.cs:368` | 1: `NpcRegenTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `HasCachedNoRouteForTest` | `src/Fineage.Zone/World/ZoneWorldNpcPathfinding.cs:656` | 1: `ZoneNoRouteCacheTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `NoRouteCachedStampForTest` | `src/Fineage.Zone/World/ZoneWorldNpcPathfinding.cs:660` | 1: `ZoneNoRouteCacheTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `NpcScriptBypassForTest` | `src/Fineage.Zone/World/ZoneWorldNpcScripts.cs:71` | 1: `NpcScriptBypassTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `NpcServiceForTest` | `src/Fineage.Zone/World/ZoneWorldNpcServices.cs:138` | 4: `ElvenMerchantExtrasTests.cs`, `NetDungeonTests.cs`, `NetFishingTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `ApplyNpcServiceForTest` | `src/Fineage.Zone/World/ZoneWorldNpcServices.cs:167` | 1: `ChainProbe.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `LoadPetForTest` | `src/Fineage.Zone/World/ZoneWorldPets.cs:961` | 1: `ChangePetNameTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ChangeClassForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs:376` | 1: `NetPledgeTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `CreateSubUnitForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs:388` | 1: `NetPledgeTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `SiegeFriendRefusedForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs:420` | 1: `SiegeFriendTruthTableTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `CrestBytesForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Crests.cs:141` | 2: `NetAllianceTests.cs`, `NetPledgeTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `HallFunctionCommandForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.HallFunctions.cs:426` | 2: `AgitDecoInfoTests.cs`, `HallFunctionTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `HallFunctionForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.HallFunctions.cs:453` | 1: `HallFunctionTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `HallItemCreateCommandForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.HallFunctions.cs:461` | 1: `HallFunctionTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ClanWarehouseStacksForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Warehouse.cs:142` | 1: `WarehouseLedgerTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ClanWarehouseForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Warehouse.cs:149` | 3: `NetManorTests.cs`, `NetPledgeTests.cs`, `WarehouseLedgerTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `RelationOfForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.Wars.cs:319` | 3: `NetAllianceTests.cs`, `NetClanWarParityTests.cs`, `NetSiegeBattleTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `ClanDetailsForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.cs:237` | 1: `NetPledgeTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `PledgeTypeOfForTest` | `src/Fineage.Zone/World/ZoneWorldPledge.cs:249` | 1: `NetPledgeTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `UpdatePvPStatusForTest` | `src/Fineage.Zone/World/ZoneWorldPvp.cs:329` | 2: `PvpPkRulesTests.cs`, `ZonePvpKarmaTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `QuestSpawnNearForTest` | `src/Fineage.Zone/World/ZoneWorldQuests.More.cs:140` | 2: `NetSagaTests.cs`, `QuestSpawnTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `CountNpcTemplateForTest` | `src/Fineage.Zone/World/ZoneWorldQuests.More.cs:166` | 4: `AdminShopTests.cs`, `NetSagaTests.cs`, `NetSummonTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `FindNpcTemplateForTest` | `src/Fineage.Zone/World/ZoneWorldQuests.More.cs:173` | 7: `AdminShopTests.cs`, `CastleManorLedgerTests.cs`, `NetFishingTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `GrantExpForTest` | `src/Fineage.Zone/World/ZoneWorldQuests.cs:253` | 2: `NetLevelUpTests.cs`, `NetPvpPkWireTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `NoteRaidBossPointsForTest` | `src/Fineage.Zone/World/ZoneWorldRaidBossPoints.cs:121` | 2: `RaidBossPointsTests.cs`, `ChainProbe.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `RaidBossRankingForTest` | `src/Fineage.Zone/World/ZoneWorldRaidBossPoints.cs:124` | 1: `RaidBossPointsTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `TryApplyRaidCurseForTest` | `src/Fineage.Zone/World/ZoneWorldRaidCurse.cs:51` | 1: `RaidCurseTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `SiegeNpcsForTests` | `src/Fineage.Zone/World/ZoneWorldSiege.Battle.cs:586` | 2: `MercTicketTests.cs`, `NetSiegeBattleTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `RemoveCircletsForTest` | `src/Fineage.Zone/World/ZoneWorldSiege.Lord.cs:375` | 1: `NetSiegeOfflineCircletTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `GeoDoorOpenForTests` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:676` | 2: `LiveDoorTests.cs`, `NetSiegeBattleTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `DoorStatusForTests` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:682` | 1: `LiveDoorTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ApplyOpenChestForTest` | `src/Fineage.Zone/World/ZoneWorldSkills.OpenChest.cs:226` | 1: `ZoneUnlockTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `SignetAffectRangeForTests` | `src/Fineage.Zone/World/ZoneWorldSkills.RestorationAndSignet.cs:295` | 1: `RestorationAndSignetTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ElementSeedCountForTest` | `src/Fineage.Zone/World/ZoneWorldSkills.Seeds.cs:151` | 1: `ZoneMysticEffectTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `TrainerServiceForTest` | `src/Fineage.Zone/World/ZoneWorldSkills.cs:81` | 3: `NetAcquireSkillTests.cs`, `TrainerFoundationTests.cs`, `ChainProbe.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `DespawnNpcForTests` | `src/Fineage.Zone/World/ZoneWorldSpawns.cs:166` | 6: `AdminShopTests.cs`, `EntityWatcherIndexTests.cs`, `NetPetTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `PendingSpawnRespawnsForTests` | `src/Fineage.Zone/World/ZoneWorldSpawns.cs:181` | 1: `TimeModelTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `DecayForTest` | `src/Fineage.Zone/World/ZoneWorldSpoil.Members.cs:212` | 1: `SpoilSweepSkillTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `ActivateSubclassForTest` | `src/Fineage.Zone/World/ZoneWorldSubclass.cs:116` | 1: `ChainProbe.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `SummonOfForTest` | `src/Fineage.Zone/World/ZoneWorldSummons.cs:804` | 7: `BodyToMindAndSummonTests.cs`, `ChangePetNameTests.cs`, `GatheringLedgerTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `TryGetEntityForTest` | `src/Fineage.Zone/World/ZoneWorldSummons.cs:810` | 4: `CursedWeaponDropTests.cs`, `NetSummonTests.cs`, `NpcHtmlTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `VillageMasterForTest` | `src/Fineage.Zone/World/ZoneWorldVillageMasters.cs:242` | 3: `ClassChangeTests.cs`, `NewbieTravelTokenTests.cs`, `ChainProbe.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | L |
| `WeddingSettingsForTests` | `src/Fineage.Zone/World/ZoneWorldWedding.cs:20` | 2: `WeddingTests.cs`, `ZoneTypeRegistryTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `WeddingActorForTests` | `src/Fineage.Zone/World/ZoneWorldWedding.cs:21` | 1: `WeddingTests.cs` | internal state | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |
| `WeddingNpcBypassForTests` | `src/Fineage.Zone/World/ZoneWorldWedding.cs:23` | 2: `WeddingTests.cs`, `ZoneTypeRegistryTests.cs` | internal state — reads a collection/index | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |

## Order of removal — one PR per batch

Each batch is one future PR and one seam. Do not mix shunts in a diff: a reviewer cannot judge a clock
change and a durability change side by side.

The order is not «biggest group first». Batch 0 is free and lowers the baseline immediately. Batch 1 comes
next because those hooks already run in production, whatever their name says. After that the list goes from
the seam that already ships (`IZoneTime`) to the ones that need a new port, and leaves the largest, most
varied group for last, split per domain.

| # | batch | hooks | seam / mechanism | why this order |
|---|---|---|---|---|
| 0 | delete dead hooks | 1 | none — delete | no behaviour to preserve; shrinks the baseline first |
| 1 | production behaviour under a test name | 18 | observation to the real port (packet, log, `CombatTrace`), mutation to the real command path, static policy to an injected port | these run in production **today** |
| 1b | name the unnamed seams | 14 | rename to `*ForTest`/`*ForTests` or close the setter; no behaviour change | a rename puts them under the same ratchet, so they cannot regrow either |
| 2 | persistence and durability | 23 | one `IPersistWorker` (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId`) + a file-write port replacing the static `AtomicJsonFile` callbacks | one worker covers the whole group, and the static callbacks are a cross-world global |
| 3 | clock and tick | 32 | `IZoneTime` (already exists) + one public `Tick(TimeSpan)` per subsystem | the port ships; most tick hooks only mean «run one step now» |
| 4 | network observation | 15 | assert on recorded `NetBridge` packets | the fake already records packets; the hooks read world indexes instead |
| 5 | combat pipeline | 50 | drive `AttackRequest`/death/NPC think, or assert on `CombatTrace` | combat hooks are the bulk of the test-injected shortcuts and share one entry |
| 6 | world fixtures | 22 | world builder in the test project | no production seam: test setup leaves `src/` entirely |
| 7 | domain state — split per domain | 70 | real command/bypass entry per domain, or observable assertions | largest and most varied; a single PR for it would be unreviewable |
| — | randomness | 0 named hooks | no batch of its own | no `*ForTest` hook substitutes a roll. The random seam already exists (`IRegionRandom` with `SeededRegionRandom`), and the only test control over randomness is a settable `SoulCrystalRandom`/`forceSuccess` — both leave with their owner's batch |

Batch 7 splits into one PR per domain, because 70 hooks in one diff cannot be reviewed:

- **7.1 clan, pledge, halls** — 15: `CreateAllyForTest`, `ReloadClansForTests`, `TryGetClanCreateExpiryForTests`, `ChangeClassForTest`, `CreateSubUnitForTest`, +10 more
- **7.2 siege, castle, doors** — 4: `SiegeNpcsForTests`, `RemoveCircletsForTest`, `GeoDoorOpenForTests`, `DoorStatusForTests`
- **7.3 pets, summons, cubics** — 3: `LoadPetForTest`, `SummonOfForTest`, `TryGetEntityForTest`
- **7.4 fishing, lottery, manor, mammon** — 5: `FishingChampionshipForTest`, `ExistsForTest`, `LotoForTest`, `MammonMerchantForTests`, `MammonBlacksmithForTests`
- **7.5 movement, regions, pathfinding** — 4: `BoatsForTests`, `LeashResetForTest`, `HasCachedNoRouteForTest`, `NoRouteCachedStampForTest`
- **7.6 telemetry, enter, packets** — 3: `TelemetryBacklogSlotsForTest`, `CommitEnterForTest`, `ReleaseCrashedSessionLeasesForTests`
- **7.7 social, trade, party, wedding** — 5: `DuelCountForTest`, `SocialListsForTests`, `WeddingSettingsForTests`, `WeddingActorForTests`, `WeddingNpcBypassForTests`
- **7.8 other domain state** — 31: `ResetForTest`, `TrySetPlayerLevelForTests`, `NpcInfoByTemplateForTests`, `ProtectionBlessingRefusesForTest`, `WieldsCursedWeaponForTest`, +26 more

## How the guard works

- `python3 scripts/check-for-tests-hooks.py --check` scans `src/` for declarations and compares `file:name`
  pairs with `docs/audit/for-tests-hooks.baseline.txt`. A new pair fails. A **removed** pair also fails until
  the baseline is rewritten in the same commit, so the file always equals the code and a shrink cannot be
  silently reverted later.
- `.github/workflows/for-tests-hooks.yml` runs it on every PR that touches `src/`, the baseline or the script,
  and on push to `dev`.
- Why a script and not a unit test: the scan is about `src/` alone, needs no build, runs in under a second
  and names the file, line and shunt in its failure message.

