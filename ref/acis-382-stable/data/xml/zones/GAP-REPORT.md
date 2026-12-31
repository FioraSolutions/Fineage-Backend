# aCis 382 Interlude C6 zone gap report (pinned `ref/acis-382-stable/data/xml/zones/`)

Lossless dumps: `EffectZone.xml`, `BossZone.xml`, `NoRestartZone.xml`, `TownZone.xml`.  
Java mirrors: `ref/acis-382-stable/java/zone/type/*.java`.

## Fineage `data/zone-types.json` rows removed (not in aCis 382)

| Mobius row name | Type | Reason |
|-----------------|------|--------|
| `Den of Evil 1` … `Den of Evil 11` | EffectZone | Absent from aCis `EffectZone.xml` (Gracia+ content) |
| `Seed of Annihilation 1` … `3` | EffectZone | Absent from aCis `EffectZone.xml` |
| `godad_swamp_monster1` … `godad_swamp_monster26` | EffectZone | aCis has `godad_swamp_pc1`…`pc26` with `skill` / `reuseDelay` stats, not Mobius `skillIdLvl` / `targetClass=Npc` |
| `valakas_ground_zone` | NoRestartZone | Absent from aCis `NoRestartZone.xml` (Mobius-only polygon) |

## Validation aligned to aCis (optional stats)

| Fineage check | aCis reference | Change |
|---------------|----------------|--------|
| BossZone missing `oustX/Y/Z` | `BossZone.java` L36 `_oustLoc` default 0; L106–109 town teleport when unset | Stop logging Error when oust coords absent |
| TownZone missing `taxById` | `TownZone.java` L15 `_castleId` default 0; Primeval XML has `townId` only (`TownZone.xml` L1057–1058) | Stop logging Error when `taxById` absent |
| NoRestartZone missing `restartTime` | `NoRestartZone.java` has no `restartTime` parameter; aCis XML zones have no such stat | Stop logging Error; treat missing as `0` (Mobius `restartAllowedTime` still optional) |

## Not yet imported from aCis (future work)

- aCis `godad_swamp_pc*` effect zones (`skill` stat vs Fineage `skillIdLvl`).
- aCis `EffectZone` uses `reuseDelay`, `targetType`, `skill`; Fineage loader still Mobius-shaped.
- aCis `NoRestartZone` XML set (6× `space_of_dimension_*`) vs Mobius extended no-restart list in `zone-types.json`.