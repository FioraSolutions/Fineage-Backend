# Mob spawn territory coverage (FIN-1039 Tier 3)

Outdoor mob spawn JSON rows carry a `territory` object when the mob roams inside a
Mobius CT 0 Interlude / aCis Interlude C6 polygon at runtime (`SpawnTerritoryPlacement`).

## Mechanism

- `tools/import_region_spawns.py` emits territories on fresh imports.
- `scripts/patch_spawn_territories.py` backfills existing maps:
  1. Match rows inside each XML spawn zone (`minZ..maxZ`, polygon, banned rings) up to the XML `count`.
  2. **Overflow containment** — attach the zone polygon to any remaining row of that `npcId` still inside the same zone (datapack row counts are authoritative when upstream XML drifted).
- `elven_starting` uses `ElvenTerritory/ElvenStarting.xml` (territory groups) while coordinates stay pinned to `InterludeSpawns.xml` via `scripts/gen_elven_spawns.py`; respawn seconds are not used for matching on that map.

## Rows that intentionally have no territory

| Category | Example | Reason |
|----------|---------|--------|
| Hand-placed / no upstream polygon | rare legacy points on `elven_starting` etc. | Coordinates fall outside every CT 0 roam zone |
| Quest maps with fixed coords only in XML | XML `<npc x="…"/>` with no territory block | Not used on `ti_quest_monsters` (Mobius uses quest territory zones) |
| Service / town NPCs | Symbol Maker `31046` on `elven_starting` | Not territory-roam mobs |
| Raid bosses | `data/raidbosses.json` | Spawn scheduler, not region JSON |
| Opt-in / smoke fixtures | maps disabled via `SpawnCatalog.IsOptInOnlyMap` | Must not affect live world (`LiveWorldSpawnGuardTests`) |
| Outside all roam polygons | rare legacy fixed points | No polygon in CT 0 Interlude spawn XML |

## Upstream count drift

`python3 scripts/patch_spawn_territories.py --check` may report hundreds of XML groups where upstream Mobius expects more mobs per zone than this datapack holds. That does not block merge; pinned maps (`ti_monsters`, `training_hall_gremlins`) must still match exactly.

Regenerate territories after editing spawn JSON: `python3 scripts/patch_spawn_territories.py` (Mobius checkout under `.cache/l2j-mobius` or pass a path).