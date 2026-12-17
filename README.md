# Fineage-Backend

C# / .NET game server for **Fineage**, an open-source reimplementation of a Lineage 2 **Interlude**-era server. It consists of a **Login** server (lobby, accounts, character roster, HTTP API) and a **Zone** server (the game world). Gameplay rules and data follow L2J **Mobius CT 0 Interlude** as the behavioural reference. The Unity client is in [FioraSolutions/Fineage](https://github.com/FioraSolutions/Fineage).

The only client transport is the custom **Fineage Net** wire (`PacketEnvelope` / `NetOpcode`, protocol 1.0). The older MessagePack V2 listener is deleted. Retail Interlude packets are used only as a mapping source for message semantics ([docs/adr/0001-custom-net-wire.md](docs/adr/0001-custom-net-wire.md), [docs/wire-coverage.md](docs/wire-coverage.md)).

Login issues an opaque handoff ticket (32-byte CSPRNG, stored in PostgreSQL as SHA-256 only). The Zone accepts it in the Net `ZoneAuth` payload and consumes it atomically once (`IHandoffStore.TryConsume` with account and `FINEAGE_ZONE_ID` in the database `WHERE` clause; TTL 30 s).

## Technologies

| Area | Technology |
| --- | --- |
| Language / runtime | C# on **.NET 10** (`net10.0` in `Directory.Build.props`); `Fineage.Net.Contract` targets `netstandard2.1` so the Unity client can compile it, `Fineage.Protocol` targets `net9.0` |
| Transport | TCP, custom `PacketEnvelope` framing (length prefix + 14-byte header + `NetCodec` payload) |
| HTTP | HTTP host inside `Fineage.Login` (register / login / status) |
| Database | **PostgreSQL** (`postgres:16-alpine` in `docker-compose.yml`), driver **Npgsql 9.0.3**; forward-only migrations |
| Security | PBKDF2-SHA256 password hashes, HMAC-SHA256 handoff tokens |
| Tests | xUnit 2.9.3, Microsoft.NET.Test.Sdk |
| Load testing | `tools/Fineage.LoadTest` headless Net bots with a consistency oracle |
| Metrics | Prometheus text endpoint, `GET /status` JSON, optional OpenTelemetry export; Prometheus / Grafana config in `monitoring/` |
| Runtime tuning | Server GC for Login and Zone, Tiered PGO for Zone |
| CI | GitHub Actions |

## Repository layout

| Path | Contents |
| --- | --- |
| `src/Fineage.Login` | Login server: Net lobby, HTTP API, handoff |
| `src/Fineage.Zone` | Zone server: world simulation, combat, skills, NPCs/AI, quests, social systems, persistence |
| `src/Fineage.Game` | Shared game rules and catalogs (items, classes, skill data, combat formulas, economy rules) |
| `src/Fineage.Accounts` | Account/character store, PostgreSQL persistence, handoff tokens |
| `src/Fineage.Net.Contract` | Wire contract: `NetOpcode`, messages, `NetCodec` (shared with the client) |
| `src/Fineage.Net.Host` | TCP host for the Net wire |
| `src/Fineage.Protocol` | Legacy DTO shapes kept for shared structures; not the on-wire opcode table |
| `src/Fineage.MobiusImport` | Mobius data import helpers |
| `src/Fineage.Agent.*` | Agent Runtime seam: contracts, identity/scopes, observation projection, command adapter |
| `data/` | Game data in JSON (items, NPCs, skills, spawns, quests, shops, zones, …) |
| `tests/` | Test projects |
| `tools/` | Load test, Mobius differential harness, data importers and audits |
| `scripts/` | Local run script, geodata fetch, data generators, CI checks |
| `docs/` | Protocol, parity, architecture and operations docs |
| `monitoring/` | Prometheus and Grafana configuration |
| `.github/workflows/` | CI workflows |

## What is done

The canonical feature list is the parity matrix [docs/mobius-parity-matrix.md](docs/mobius-parity-matrix.md). As of 2026-12-16 it counts **104 of 109 systems implemented**; 11 systems have full and 9 partial linked behavioural parity evidence, so "implemented" below does not always mean "verified 1:1".

**Login, lobby and accounts**
- Net lobby flow: `Hello` → `Auth` → `CreateCharacter` / roster → `SelectCharacter` → `Handoff`, plus delete/restore on the same connection.
- Character creation for the Interlude base classes of all five races; race starter kits.
- HTTP API on Login: `POST /api/auth/register`, `POST /api/auth/login`, `GET /api/status`.
- Accounts and characters are stored only in PostgreSQL. Account login bans are enforced.

**World**
- Enter world with the Net bootstrap (`EntitySpawn`, `PlayerStats`, `UserInfo`, `ItemList`, `SkillList`, `ShortCutInit`) and AOI fan-out to peers; logout and return to the lobby.
- Spawns from `data/spawns/*.json` (Mobius-style); all enabled maps are loaded by default. Raid and grand boss schedules, day/night spawn swap, walking routes, boats, monster race.
- Geodata LOS, `MoveCheck` and A* pathfinding brought in line with Mobius; doors; zone types (peace, arena, water, swamp, damage, jail, siege, …).
- Movement, sit/stand, run/walk with validation against geodata.

**Simulation**
- One `RegionTickScheduler` with a 200 ms step; the world is split into region containers with region bodies, optional parallel region workers, and global actors for world-wide systems (bosses, sieges, olympiad, lottery) ([docs/architecture/zone-simulation.md](docs/architecture/zone-simulation.md)).
- Grid AOI / knownlist with relocation tracking; Mobius-style microregion activation with the 90 s AI lease.
- One world time model (`IZoneTime`).

**Combat and skills**
- One attack pipeline for melee and bow (hit/miss/crit/shield/shots/position), exact-ms hit and ready timers, deferred moves during a swing.
- Physical and magic skills, blow/lethal, buffs/debuffs and stat functions, cast conditions, DoTs, spoil/sweep, CP as a damage buffer, death/exp/karma/restart, PvP flag.
- Stat broadcasts to knownlist watchers through one path; golden matrices for physical auto-attack, magic damage and derived stats against Mobius.

**NPCs and AI**
- NPC templates regenerated from pinned Mobius CT0 data (`data/npcs.json`, 6520 NPCs), minions, NPC shots, heal/buff/debuff support, guards, aggro/hate with LOS.
- NPC HTML dialogs, teleporters, warehouses, village masters; scripted NPC framework for event/quest NPCs.
- Behavioural AI reference differential (44 scenes).

**Items, economy and progression**
- Inventory, equipment, warehouses, freight, shops, multisell, wear/try-on, trade, private stores, manufacture, enchant, augmentation, crystallize, craft and recipes, manor.
- Auditable double-entry economy ledger with a hash-chained journal; economy replies wait for the durable commit.
- Skill learn trees, class transfers, subclass, noblesse, henna; pets, servitors, cubics, mounts.

**Quests**
- 317 of 344 Mobius quests are structurally wired, 27 partial, none missing ([docs/QUEST_STATUS.md](docs/QUEST_STATUS.md)); 47 have golden scenarios replayed from the Mobius scripts, 7 run end-to-end over Net. The newbie tutorial (Q255) is server-driven and 1:1 with Mobius.

**Social and end-game systems**
- Party, command channel, party matching, friends/block, wedding, chat channels, petitions, duels, clan wars, alliance, clan halls, castle siege, Seven Signs, olympiad, fishing and championship, cursed weapons, lottery, community board, macros, user commands, GM admin commands.

**Persistence**
- Character state, items, skills, quests and social lists in PostgreSQL.
- World subsystems (boss schedule, Seven Signs, olympiad, lottery, raid boss points, punishments, …) in the `world_state` table, committed in the same transaction as the economy ledger.
- Startup state audit, graceful shutdown flush, fast relog chains.

**Data integrity**
- Required-data registry: missing rows fail at boot by name. Item, NPC and skill data are pinned to Mobius CT0 and checked in CI.

**Operations, tests and CI**
- Liveness/readiness endpoints, Prometheus metrics, Grafana dashboard and alert rules.
- Load-test bots with mixed scenarios and a consistency oracle; reconnect-storm and economy fault-injection tests.
- CI: `build-and-test` (unit, integration with PostgreSQL, simulation perf), load-test smoke, format check, data reproducibility checks, Net contract sync with the client, `*ForTest` hook freeze, workflow lint; scheduled AI differential, backup/restore drill and endurance runs.

## In progress / not done yet

Based on open issues:
- Parity verification: most implemented systems still lack linked behavioural parity evidence; the independent Mobius source-pass audit and the production-ready Interlude program are open epics.
- Scripted boss, area and NPC AI tail.
- Late content follow-ups: Seven Signs, siege, olympiad, raids.
- Noblesse grant through quest 247 instead of a custom request; Skill Transfer at the Healer Trainer.
- Leave path blocking the simulation thread on economy persist.
- Removing `*ForTest` hooks from production code, and test-host shutdown issues.
- Backup/restore drill and verified RPO/RTO.
- Server security platform (anti-cheat, anti-bot, protocol/session hardening).
- Zone modularization residuals; client UI for private store / craft / manufacture.

## Run locally

Requirements: .NET 10 SDK, Docker (for PostgreSQL) or a PostgreSQL instance on `localhost:5432`.

One script starts PostgreSQL (docker compose), builds, and runs Login + Zone on localhost:

```bash
./scripts/run-local-net.sh start    # Login Net 9106, Login HTTP 5080, Zone 9777
./scripts/run-local-net.sh status
./scripts/run-local-net.sh stop
```

`start` runs `scripts/fetch-geodata.sh` and sets `FINEAGE_GEODATA_REQUIRED=1`, so the Zone loads the geodata regions listed in `data/geodata-regions.json`. A missing region is reported by name and the script exits. `FINEAGE_GEODATA_REQUIRED=0 ./scripts/run-local-net.sh start` keeps the stub height clamp.

The script enables GM commands by default (`FINEAGE_ZONE_ADMIN=1`); allowed character names are in [data/admin-characters.json](data/admin-characters.json). Examples: `//gmshop`, `//setlevel 80`, `//give <itemId> [count]`, `//buff`, `//teleport x y z`, `//town <name>`, `//towns` ([data/gm-teleports.json](data/gm-teleports.json)). Use `FINEAGE_ZONE_ADMIN=0` to disable.

To connect the Unity client to this local server, use **Fineage → Play Local** in the Unity Editor.

Self-tests:

```bash
dotnet run --project src/Fineage.Login -- --selftest
dotnet run --project src/Fineage.Zone -- --selftest
```

## Tests

PostgreSQL must be reachable (the tests create throwaway schemas):

```bash
docker compose up -d postgres
dotnet test
```

## Documentation

| Doc | Role |
| --- | --- |
| [docs/net-protocol.md](docs/net-protocol.md) | Live wire source of truth: lobby/zone Net opcodes, presence, Postgres, enter-world order |
| [docs/adr/0001-custom-net-wire.md](docs/adr/0001-custom-net-wire.md) | Why Login + Zone speak `PacketEnvelope` 1.0 |
| [docs/wire-coverage.md](docs/wire-coverage.md) | Retail packet → `NetOpcode` mapping and handler wiring |
| [docs/mobius-parity-matrix.md](docs/mobius-parity-matrix.md) | Mobius CT0 ↔ Fineage parity matrix |
| [docs/QUEST_STATUS.md](docs/QUEST_STATUS.md) | Quest implementation and golden coverage |
| [docs/combat-parity.md](docs/combat-parity.md) | Combat checklist vs Mobius |
| [docs/spawn-world-coverage.md](docs/spawn-world-coverage.md) | Spawn maps and hosted defaults |
| [docs/MOBIUS_XML_REF.md](docs/MOBIUS_XML_REF.md) | Mobius CT0 XML → `data/` |
| [docs/architecture/zone-simulation.md](docs/architecture/zone-simulation.md) | Tick, regions, actors, ledger |
| [docs/architecture/economy-persistence-pipeline.md](docs/architecture/economy-persistence-pipeline.md) | Economy persistence pipeline |
| [docs/architecture/world-state-storage.md](docs/architecture/world-state-storage.md) | World subsystems in PostgreSQL |
| [docs/architecture/required-data.md](docs/architecture/required-data.md) | Required game data policy |
| [docs/ZONE_MODULARIZATION.md](docs/ZONE_MODULARIZATION.md) | Zone modularization status |
| [tools/Fineage.LoadTest/README.md](tools/Fineage.LoadTest/README.md) | Load-test bots |

## License

Fineage-Backend is open source under the [Apache License 2.0](LICENSE), the same license as the [Fineage client](https://github.com/FioraSolutions/Fineage).
