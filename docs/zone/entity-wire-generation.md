# Entity wire generation (CL-4 / CL-4B)

## Registry

- Single zone-scoped map: `EntityIdMap` owned by `NetZoneServer`. `ZoneWorld` bootstraps with its own `EntityIdMap` during world load (NPC `BeginLife`); `NetZoneServer` reuses that instance when it is already an `EntityIdMap`, otherwise attaches a fresh map.
- `ZoneWorld` and `NetZoneServer` share one `EntityIdMap` instance (`EntityWireGenerations`); entity `WireGeneration` is set at `PlaceEntity` / enter / `RegisterNpcPawn`, not by scanning `_byId` at net startup.
- `BeginLife(objectId)` bumps generation (wraps `uint.MaxValue` → `1`). Entries are **not** removed on despawn; the map only grows with distinct object ids that have ever begun a life in this zone process.
- **Memory:** one `int → uint` per object id that has used `BeginLife`. Object ids are reused after NPC death / item pickup; the map retains the latest generation for that id until the zone process exits. There is no explicit cap beyond distinct ids seen at runtime (production ids come from the zone allocator).

## `_byId` insertion (world entities)

| Path | Mechanism |
|------|-----------|
| Players | `ZoneWorld.More.Enter` → `_byId[entity.ObjectId] = entity` after `BindPlayerWireGenerationFromRegistry` |
| NPCs (spawns, quests, doors, boats, minions, pets, summons) | `RegisterNpcPawn` → `AssignEntityWireLife` + `_byId.Add` |
| Tests | `PlaceEntity` → `AssignEntityWireLife` when `WireGeneration==0` + `_byId.Add` |
| Monster race runners | **Not** in `_byId` — client visuals via `MonRaceInfo`; wire life is `BeginEntityWireLife` at race open, despawn uses registry generation |

Destroyed doors restored through the same `RegisterNpcPawn` / materialize path as other NPCs (new pawn, new `BeginLife` when the slot respawns).

## Messages **with** entity generation (encoded today)

See `EntityWireGenerationReflectionTests.ExpectedGenerationTypes` for the authoritative list (StatusUpdate, AttackState, UserInfo, PlayerStats, EtcStatusUpdate, EntityDie, EntityDespawn, DropItem, MoveState, ChangeMoveType, ChangeWaitType, SocialAction, EntitySpawn, PositionCorrection, AttackStance).

Generation `0` is never sent: `EntityWireEncodeGuard` logs and drops at encode time.

## Messages **without** generation (CL-4B backlog)

| Opcode / message | Notes |
|------------------|--------|
| `Revive` | Object id only |
| `TeleportToLocation` | Object id only |
| `GetItem` | Picker + item object ids |
| `TargetSelected` / `TargetUnselected` | Target + selector ids |
| `MagicSkillLaunched` / `MagicSkillUse` | Caster id in payload |
| `CreatureSay` | Speaker object id |
| `AutoSoulShot` | Item id only |
| `MonRaceInfo` | Runner ids in packet body, no generation field |
| `VehicleInfo` / `VehicleDeparture` | Boat ids |
| `DoorStatus` | Door object id |
| Inventory / chat / quest opcodes | No entity generation field on wire |

Knownlist despawn carries `KnownlistRemoval(objectId, wireGeneration)` captured from the live entity (no registry fallback); `despawnSelf` uses the same guard as forget packets.

## `origin/dev` failure evidence (before this PR)

On `origin/dev` (`da5b12cd`), `EntityIdMap.AllocateOrGet` does not bump on reuse — mob respawn reuses generation `1`:

```
Failed Fineage.Zone.Tests.EntityIdMapTests.Second_life_on_same_object_id_must_bump_generation_CL4
Assert.Equal() Failure: Values differ
Expected: 2
Actual:   1
```