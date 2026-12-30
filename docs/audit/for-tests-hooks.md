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
| declarations `*ForTest` / `*ForTests` in `src/` | **5** |
| distinct hooks (file + name) | **5** |
| frozen in `docs/audit/for-tests-hooks.baseline.txt` | **5** |
| referenced by at least one test or tool | 5 |
| referenced by nothing (dead) | 0 |
| reachable from production code (`dangerous`) | 1 |
| test seams **without** `ForTest` in the name (below) | 77 |

The issue estimated ~106. A plain `rg ForTests src/` returns 104 **lines**, which misses every singular
`ForTest` hook, every overload and the field/property forms — that is why the numbers differ. The
declaration count above is the real number, and the baseline freezes it.

Of the 5, 1 are already on the production path (batch 1), 0 are dead (batch 0), and the remaining 4 are
reached only from `tests/` and `tools/`.

There was no baseline to compare against before this PR (`rg ForTests scripts/ .github/ tools/` finds
nothing), so there was no existing guard: this was the first one and it started at the then-current number.

## Shunts — what a hook stands in for

| shunt | hooks | what it substitutes | how the seam removes it |
|---|---|---|---|
| `dangerous` — changes production behaviour | 1 | the hook is read or invoked by production code, not only by a test | move observability to the real port (log, metric, wire) and mutation to the real command path |
| `time` — time | 0 | the production clock or one simulation step: it substitutes «now», or runs a tick by hand | `IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for ticks expose one public `Tick` instead of per-subsystem tick hooks |
| `random` — randomness | 0 | a roll: crit, drop, skill success | the seam already exists: `IRegionRandom` / `SeededRegionRandom` (`src/Fineage.Zone/Simulation/RegionRandom.cs`) is seeded per (world seed, purpose, region), so thread it into the rolling subsystem instead of a settable field |
| `persistence` — disk / durability | 0 | persistence: the snapshot worker, the durable economy commit, file writes | one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port instead of static callbacks |
| `network` — network observation | 0 | fan-out and audience: who received a packet, what entered a frame | assert on the packets the fake `NetBridge` already records, instead of reading world indexes |
| `combat` — combat pipeline | 2 | damage, kills, swings, casts: a test-injected shortcut into the combat pipeline | drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that |
| `fixture` — world fixture | 1 | state setup: spawn, placement, party, stats — what a player or the spawn system does in production | no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` |
| `state` — domain state | 1 | reading or forcing domain internals: a collection, a state machine, a stored value (clan, hall, siege, pets, fishing, telemetry, the enter sequence) | go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour |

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
| `ResetAttackCycle` | `src/Fineage.Zone/Combat/AttackState.cs:54` | <summary>Test hook: forget the swing in flight so the next attack starts at once.</summary> |
| `SetComplexBlock` | `src/Fineage.Zone/Geo/GeoEngine.Region.cs:30` | <summary>Test hook: overwrite one block as complex with given per-cell (height, nswe).</summary> |
| `AppendPeerSpawns` | `src/Fineage.Zone/Net/NetEnterSpawnRecord.cs:13` | Canonical enter spawn frame ordering for tests and handlers. Presence spawns follow known entity order; peer |
| `CommitEconomyOffStep` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:319` | <summary>Test hook: the logout commit an off-step leaver runs (PersistUnlinkSnapshot), on the caller thread.</summary> |
| `KillPlayerByNpcOnStep` | `src/Fineage.Zone/World/ZoneWorld.More.cs:80` | Test hook: kill <paramref name="player"/> as if <paramref name="killer"/> had landed the final blow, so the |
| `SummonDiedOnStep` | `src/Fineage.Zone/World/ZoneWorld.More.cs:87` | <summary>Test hook: run <see cref="SummonDied"/> on the simulation thread.</summary> |
| `DecreaseSkillsOnDelevelOnStep` | `src/Fineage.Zone/World/ZoneWorld.More.cs:94` | <summary>Test hook: run Mobius <c>checkPlayerSkills</c> without going through a death.</summary> |
| `AdvanceDotDamage` | `src/Fineage.Zone/World/ZoneWorldAbnormals.Tick.cs:128` | <summary>Test hook: run one DOT tick pass for a target without the region scheduler.</summary> |
| `RunAbnormalTickAsync` | `src/Fineage.Zone/World/ZoneWorldAbnormals.Tick.cs:135` | <summary>Test hook: run one abnormal expiry pass and fan-out clears.</summary> |
| `AbnormalSnapshot` | `src/Fineage.Zone/World/ZoneWorldAbnormals.Tick.cs:158` | <summary>Test hook: PartySpelled / TargetStatus wire snapshot.</summary> |
| `RunCombatTimersUntil` | `src/Fineage.Zone/World/ZoneWorldAttack.cs:215` | <summary>Test hook: drain the timers due by <paramref name="untilUnixMs"/> (each at its due ms) without a tick.</summary> |
| `RunDamageTriggersOnStep` | `src/Fineage.Zone/World/ZoneWorldCastInterrupt.cs:72` | <summary>Test hook: hand damage to a player from an attacker (Mobius onCreatureDamageReceived path).</summary> |
| `ReloadClansFromStore` | `src/Fineage.Zone/World/ZoneWorldClan.cs:135` | <summary>Test hook: reread clan rows the store gained after boot (siege registration reads this cache).</summary> |
| `ProtectionBlessingRefusesAttack` | `src/Fineage.Zone/World/ZoneWorldCombat.cs:350` | <summary>Test hook: the PlayableAI blessing gate using the live effect, not a skill id.</summary> |
| `CubicActionUsesMagicAtk` | `src/Fineage.Zone/World/ZoneWorldCubics.cs:529` | <summary>Test hook: offensive cubic actions participate in M.Atk debuff land rolls.</summary> |
| `AdvanceCubics` | `src/Fineage.Zone/World/ZoneWorldCubics.cs:605` | test hooks |
| `ApplyPlayerDeathOnStep` | `src/Fineage.Zone/World/ZoneWorldDeath.cs:41` | <summary>Test hook: full player death pipeline with a killer object id.</summary> |
| `AdvanceDuels` | `src/Fineage.Zone/World/ZoneWorldDuels.cs:709` | test hooks |
| `SkillDamagePlayer` | `src/Fineage.Zone/World/ZoneWorldDuels.cs:724` | <summary>Test hook: a skill hit of <paramref name="damage"/> from <paramref name="attacker"/> on a player.</summary> |
| `SocialListsOf` | `src/Fineage.Zone/World/ZoneWorldFriends.cs:18` | <summary>Test hook: the live lists of a player in the world.</summary> |
| `DropDeathLoot` | `src/Fineage.Zone/World/ZoneWorldGround.cs:101` | <summary>Test hook: roll + drop death loot for <paramref name="npcId"/> as if <paramref name="killer"/> killed it here.</summary> |
| `StageCharacterDeletedClosure` | `src/Fineage.Zone/World/ZoneWorldGroundBoot.cs:216` | Test hook: stages one event's closing moves into the journal and hands the rows to the store with the marks, the |
| `RemoveGround` | `src/Fineage.Zone/World/ZoneWorldGroundLedger.cs:48` | <summary>Test seam: despawn a ground stack without posting a ledger move.</summary> |
| `SpawnFolkNpc` | `src/Fineage.Zone/World/ZoneWorldMammon.cs:39` | <summary>Test hook: a talkable (non-attackable) template NPC at a point.</summary> |
| `SpawnMonsterAt` | `src/Fineage.Zone/World/ZoneWorldManor.Sow.cs:218` | <summary>Test hook: spawn a template monster at a point (no respawn bookkeeping beyond the normal spawn).</summary> |
| `LeashReset` | `src/Fineage.Zone/World/ZoneWorldNpcMovement.cs:350` | <summary>Test seam: run the leash check with explicit ini values and no outbound buffer.</summary> |
| `TestApplyNpcDebuffSupport` | `src/Fineage.Zone/World/ZoneWorldNpcSkills.Members.cs:70` | <summary>Test hook: land an NPC debuff/support row on a target immediately (aCis reflect + raid rules).</summary> |
| `CastNpcSupport` | `src/Fineage.Zone/World/ZoneWorldNpcSkills.Members.cs:430` | <summary>Test hook: force a support cast (heal/buff/debuff) ignoring AI chance gates.</summary> |
| `CastNpcSuicide` | `src/Fineage.Zone/World/ZoneWorldNpcSkills.Members.cs:448` | <summary>Test hook: force Death Bomb (AoE + self-die) ignoring HP%/chance gates.</summary> |
| `SetPlayerHp` | `src/Fineage.Zone/World/ZoneWorldParty.cs:195` | <summary>Test hook: set a player's HP through the normal vitals fanout (party bars included).</summary> |
| `TryAcceptPetitionAsync` | `src/Fineage.Zone/World/ZoneWorldPetitions.cs:113` | <summary>GM accepts a pending petition into consultation (admin / test seam).</summary> |
| `AdvancePetFeed` | `src/Fineage.Zone/World/ZoneWorldPets.cs:950` | test hooks |
| `RequestDelegation` | `src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs:402` | <summary>Test hook: the village master change_clan_leader request, stored for the next start.</summary> |
| `RefusesSiegeFriendlyFire` | `src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs:420` | <summary>Test hook: the Mobius <c>Player.isSiegeFriend</c> gate, including its SysMsg 2158 side effect.</summary> |
| `CrestBytes` | `src/Fineage.Zone/World/ZoneWorldPledge.Crests.cs:141` | <summary>Test hook: the stored crest bytes (null when absent).</summary> |
| `AddClanWarehouseItem` | `src/Fineage.Zone/World/ZoneWorldPledge.Halls.cs:267` | <summary>Test hook: drop items straight into a clan warehouse.</summary> |
| `ClanWarehouseStacks` | `src/Fineage.Zone/World/ZoneWorldPledge.Warehouse.cs:142` | <summary>Test hook: the clan warehouse's stack object ids.</summary> |
| `RelationBitsOnStep` | `src/Fineage.Zone/World/ZoneWorldPledge.Wars.cs:319` | <summary>Test hook: both clans declare on each other (skips the size rules), relations re-sent.</summary> |
| `RelationBitsOnStep` | `src/Fineage.Zone/World/ZoneWorldPledge.Wars.cs:319` | <summary>Test hook: relation bits <paramref name="subject"/> shows to <paramref name="viewer"/>.</summary> |
| `SetClanReputation` | `src/Fineage.Zone/World/ZoneWorldPledge.cs:214` | <summary>Test hook: set a clan's reputation (persisted, broadcast).</summary> |
| `SetClanLevel` | `src/Fineage.Zone/World/ZoneWorldPledge.cs:226` | <summary>Test hook: set a clan's level directly (persisted, broadcast).</summary> |
| `UpdatePvPStatusOnHit` | `src/Fineage.Zone/World/ZoneWorldPvp.cs:371` | <summary>Test hook: apply PvP status as if <paramref name="attacker"/> damaged <paramref name="target"/>.</summary> |
| `UpdatePvPKarmaOnKill` | `src/Fineage.Zone/World/ZoneWorldPvp.cs:378` | <summary>Test hook: run kill karma/PK rules.</summary> |
| `ApplyQuestKillEntity` | `src/Fineage.Zone/World/ZoneWorldQuestSpawns.cs:289` | <summary>Test hook: kill credit as a dying NPC gives it (owned spawns included).</summary> |
| `SpawnQuestNpcNear` | `src/Fineage.Zone/World/ZoneWorldQuests.More.cs:83` | <summary>Test hook: place a talk NPC and run <c>spawn_npc</c> outcomes near it.</summary> |
| `CountNpcByTemplate` | `src/Fineage.Zone/World/ZoneWorldQuests.More.cs:97` | <summary>Test hook: count live NPCs with the given template id.</summary> |
| `FindNpcByTemplate` | `src/Fineage.Zone/World/ZoneWorldQuests.More.cs:104` | <summary>Test hook: first live NPC with the given template id.</summary> |
| `ApplyQuestExp` | `src/Fineage.Zone/World/ZoneWorldQuests.cs:243` | <summary>Test hook: run the exp/sp → level-up pipeline the way a kill reward does.</summary> |
| `ApplyQuestKillReward` | `src/Fineage.Zone/World/ZoneWorldQuests.cs:256` | <summary>Test hook: run the kill-reward split exactly like a dying mob does (reads <see cref="ZoneEntity.DamageBy"/>).</summary> |
| `ApplyQuestAttackHit` | `src/Fineage.Zone/World/ZoneWorldQuests.cs:279` | <summary>Test hook: one landed hit by <paramref name="attacker"/> on <paramref name="npc"/>.</summary> |
| `PendingRequests` | `src/Fineage.Zone/World/ZoneWorldRequests.cs:109` | <summary>Test hook: the pending asks on the board, ascending target order.</summary> |
| `AdvanceSevenSignsAsync` | `src/Fineage.Zone/World/ZoneWorldSevenSigns.cs:32` | <summary>Admin and test hook: runs the Seven Signs actor now; true when the period moved on.</summary> |
| `DischargeSoulshot` | `src/Fineage.Zone/World/ZoneWorldShots.cs:263` | <summary>Test seam: fire the soulshot charge as a swing would, then run the auto recharge.</summary> |
| `AdvanceSieges` | `src/Fineage.Zone/World/ZoneWorldSiege.Battle.cs:576` | <summary>Test hook: one simulation pass of the siege timers.</summary> |
| `SpawnSiegeArtifact` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:587` | <summary>Test hook: place the holy artifact of <paramref name="castleId"/> next to the given point.</summary> |
| `LoadCastleDoorsFromTable` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:603` | <summary>Test hook: worlds with injected geo start without doors; give them a door table and spawn the gates.</summary> |
| `ApplySiegeStructureHit` | `src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs:614` | <summary>Test hook: one landed hit of <paramref name="damage"/> through the siege structure gate.</summary> |
| `SpawnedNpcs` | `src/Fineage.Zone/World/ZoneWorldSignets.cs:201` | <summary>Test hook: every live NPC in the world (signets included).</summary> |
| `StepSimulationWithoutEconomyWait` | `src/Fineage.Zone/World/ZoneWorldSimulation.cs:77` | <summary>Test hook: one live-loop step, leaving the durable economy on the worker queue.</summary> |
| `RunSimulationStep` | `src/Fineage.Zone/World/ZoneWorldSimulation.cs:90` | <summary>Test hook: one full scheduler step, then waits for async fan-out to finish.</summary> |
| `EnterAoi` | `src/Fineage.Zone/World/ZoneWorldSkills.Effects.cs:206` | <summary>Test hook: puts an entity into the AOI, which a spawn does through <c>MaterializeSpawn</c>.</summary> |
| `ApplyOpenChestOnStep` | `src/Fineage.Zone/World/ZoneWorldSkills.OpenChest.cs:226` | <summary>Test hook: run the open payload (keys already assumed spent).</summary> |
| `SoulAbsorb` | `src/Fineage.Zone/World/ZoneWorldSoulCrystals.cs:161` | <summary>Test hook: the Soul Crystal skill landed on <paramref name="npc"/> from <paramref name="player"/>.</summary> |
| `ApplySoulCrystalOnKill` | `src/Fineage.Zone/World/ZoneWorldSoulCrystals.cs:168` | <summary>Test hook: <paramref name="npc"/> died to <paramref name="killer"/> (soul crystal step only).</summary> |
| `DespawnNpcNow` | `src/Fineage.Zone/World/ZoneWorldSpawns.cs:174` | <summary>Test hook: despawn an NPC (corpse decay path) so its respawn timer starts.</summary> |
| `AdvanceSpawnSystem` | `src/Fineage.Zone/World/ZoneWorldSpawns.cs:181` | <summary>Test hook: advance respawn timers without waiting on the simulation loop.</summary> |
| `LivingAttackableNpcs` | `src/Fineage.Zone/World/ZoneWorldSpoil.Members.cs:200` | <summary>Test hook: up to <paramref name="take"/> living attackable NPCs.</summary> |
| `SummonOfOnStep` | `src/Fineage.Zone/World/ZoneWorldSummons.cs:1259` | test hooks |

### Settable state members that only tests assign

Production never writes these; a test assigns them directly. Some are legitimate configuration whose
production value comes from a default initializer or an env var — those only need the setter closed. The
rest are the same kind of seam as a `*ForTests` setter, just without the name.

| member | file:line | written by |
|---|---|---|
| `TransferDamageToObjectId` | `src/Fineage.Zone/World/ZoneEntity.Members.Combat.cs:60` | `IncomingDamageTests.cs:253`, `IncomingDamageTests.cs:280` |
| `TestCombatFuncs` | `src/Fineage.Zone/World/ZoneEntity.Members.Combat.cs:63` | `AttackExtendedSplashTests.cs:327`, `IncomingDamageTests.cs:213` |
| `SessionOwner` | `src/Fineage.Zone/World/ZoneWorld.Members.Leave.cs:248` | `EnterBurstHpTests.cs:72`, `NetEnterFenceRollbackTests.cs:148` |
| `EconomyReplyCarryBudget` | `src/Fineage.Zone/World/ZoneWorldEconomyCarry.cs:20` | `EconomyReplyCarryTests.cs:55` |
| `FishingTable` | `src/Fineage.Zone/World/ZoneWorldFishing.cs:56` | `NetFishingTests.cs:60` |
| `EnterChainBudget` | `src/Fineage.Zone/World/ZoneWorldLogoutChain.cs:23` | `RelogChainsAfterLogoutSaveTests.cs:59`, `SameSessionReenterBarrierTests.cs:141` |
| `SubclassRequireQuests` | `src/Fineage.Zone/World/ZoneWorldSubclass.cs:52` | `NetSubclassTests.cs:226` |
| `WireSessionId` | `src/Fineage.Zone/ZoneSession.cs:19` | `NetBypassRefusalLeakTests.cs:281`, `NetBypassRefusalLeakTests.cs:309` |

## First: hooks that change production behaviour

These are read or invoked by `src/` itself — every start, every melee hit, every rendered page, every
atomic write. They change what production does (unbounded memory growth, a static callback in the
durability path, a **public** mutator any assembly can call), so they go first; every other batch is
cosmetic next to them.

| hook | file:line | production use | what it changes | how to remove | S/M/L |
|---|---|---|---|---|---|
| `_enabledForTests` | `src/Fineage.Zone/World/SimulationSyncIoStrictMode.cs:9` | `src/Fineage.Zone/World/SimulationSyncIoStrictMode.cs:11` | production reads or mutates state through the hook | (a) move observability to the real port (log, metric, wire) and mutation to the real command path | M |

## Dead hooks (no test, no shipping caller)

Nothing in `tests/`, `tools/` or shipping code references these. Deleting them is the cheapest batch and
shrinks the baseline immediately. «Only another hook calls it» still counts as dead: a chain of hooks that
only tests start is a hook chain, not production.

| hook | file:line | called from another hook |
|---|---|---|

## Full inventory, grouped by shunt

`tests` is how many test/tool files name the hook (up to three listed).

### changes production behaviour (`dangerous`) — 1

**What they stand in for:** the hook is read or invoked by production code, not only by a test.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `_enabledForTests` | `src/Fineage.Zone/World/SimulationSyncIoStrictMode.cs:9` | — | production behaviour | (a) move observability to the real port (log, metric, wire) and mutation to the real command path | M |

### combat pipeline (`combat`) — 2

**What they stand in for:** damage, kills, swings, casts: a test-injected shortcut into the combat pipeline.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `SetEnableExtendedAttackSplashForTests` | `src/Fineage.Zone/ZoneCombatSettings.cs:50` | 1: `AttackExtendedSplashTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |
| `ResetEnableExtendedAttackSplashForTests` | `src/Fineage.Zone/ZoneCombatSettings.cs:53` | 1: `AttackExtendedSplashTests.cs` | the combat pipeline | (a) drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a trace already exists (`CombatTrace`) assert on that | S |

### world fixture (`fixture`) — 1

**What they stand in for:** state setup: spawn, placement, party, stats — what a player or the spawn system does in production.

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `SetEnabledForTests` | `src/Fineage.Zone/World/SimulationSyncIoStrictMode.cs:13` | 1: `SameSessionReenterBarrierTests.cs` | world fixture — spawn/placement setup | (c) no production seam needed: a world builder in the test project (spawn through the real enter path), then delete the hook from `src/` | S |

### domain state (`state`) — 1

**What they stand in for:** reading or forcing domain internals: a collection, a state machine, a stored value (clan, hall, siege, pets, fishing, telemetry, the enter sequence).

| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |
|---|---|---|---|---|---|
| `ResetTruncationWarnForTests` | `src/Fineage.Zone/World/AttackSplashWireSnapshot.cs:53` | 1: `AttackExtendedSplashTests.cs` | internal state — forces a domain transition | (a) go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to observable behaviour | M |

## Order of removal — one PR per batch

Each batch is one future PR and one seam. Do not mix shunts in a diff: a reviewer cannot judge a clock
change and a durability change side by side.

The order is not «biggest group first». Batch 0 is free and lowers the baseline immediately. Batch 1 comes
next because those hooks already run in production, whatever their name says. After that the list goes from
the seam that already ships (`IZoneTime`) to the ones that need a new port, and leaves the largest, most
varied group for last, split per domain.

| # | batch | hooks | seam / mechanism | why this order |
|---|---|---|---|---|
| 0 | delete dead hooks | 0 | none — delete | no behaviour to preserve; shrinks the baseline first |
| 1 | production behaviour under a test name | 1 | observation to the real port (packet, log, `CombatTrace`), mutation to the real command path, static policy to an injected port | these run in production **today** |
| 1b | name the unnamed seams | 77 | rename to `*ForTest`/`*ForTests` or close the setter; no behaviour change | a rename puts them under the same ratchet, so they cannot regrow either |

**Batch 2 — file-write port (#1242):** former `BeforeReplaceForTests` / `BeforeDirectorySyncForTests` statics are removed. Durable steps are `IDurableFileOps.WriteExclusiveWithFlushToDisk`, `AtomicReplace`, `SyncDirectory` with production `OsDurableFileOps`; `AtomicJsonDurableWriter` requires the port in its constructor (no nullable observer). Durability tests use delegating `IDurableFileOps` implementations in the test assembly.

| 5 | combat pipeline | 2 | drive `AttackRequest`/death/NPC think, or assert on `CombatTrace` | combat hooks are the bulk of the test-injected shortcuts and share one entry |
| 6 | world fixtures | 1 | world builder in the test project | no production seam: test setup leaves `src/` entirely |
| 7 | domain state — split per domain | 1 | real command/bypass entry per domain, or observable assertions | largest and most varied; a single PR for it would be unreviewable |
| — | randomness | 0 named hooks | no batch of its own | no `*ForTest` hook substitutes a roll. The random seam already exists (`IRegionRandom` with `SeededRegionRandom`), and the only test control over randomness is a settable `SoulCrystalRandom`/`forceSuccess` — both leave with their owner's batch |

Batch 7 splits into one PR per domain, because 1 hooks in one diff cannot be reviewed:

- **7.1 other domain state** — 1: `ResetTruncationWarnForTests`

## How the guard works

- `python3 scripts/check-for-tests-hooks.py --check` scans `src/` for declarations and compares `file:name`
  pairs with `docs/audit/for-tests-hooks.baseline.txt`. A new pair fails. A **removed** pair also fails until
  the baseline is rewritten in the same commit, so the file always equals the code and a shrink cannot be
  silently reverted later.
- `.github/workflows/for-tests-hooks.yml` runs it on every PR that touches `src/`, the baseline or the script,
  and on push to `dev`.
- Why a script and not a unit test: the scan is about `src/` alone, needs no build, runs in under a second
  and names the file, line and shunt in its failure message.

