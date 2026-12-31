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

## Imported via `tools/import_acis_zones.py`

| aCis source | Fineage rows | Notes |
|-------------|--------------|--------|
| `godad_swamp_pc1` … `godad_swamp_pc26` | `EffectZone` in `data/zone-types.json` | Importer maps `skill`→`skillIdLvl`, `reuseDelay`→`reuse`. aCis XML comment typo `godad_swamp_pcr21` is normalized to **`godad_swamp_pc21`**. |

## Runtime parity gaps (PR B — not data)

Pinned `EffectZone.java` behavior vs current Fineage `TickEffectZones` / `ApplyEffectPulse`:

| aCis | Fineage today | PR |
|------|----------------|-----|
| One `chance` roll per creature per zone tick; on success, try every configured skill | One `chance` roll per player per zone tick; on success, `ApplyEffectPulse` runs **both** skills | **Match:** both skills share the same 70% gate for `godad_swamp_pc*` |
| `skill.checkCondition(self, self, false)` before each effect | Debuff land roll only when `!BypassConditions` (no full `checkCondition`) | **PR B** |
| `getFirstEffect(skillId)==null` before apply | `Abnormals.Any(a => a.Id == skillId)` skip | Aligned |
| Zone-wide `scheduleAtFixedRate(initialDelay, reuseDelay)` | Per-player per-zone `due[name]` timers | **PR B** if strict phase parity required |
| `targetType` default `Playable` via `isAffected` | Effect ticks iterate `Players()` only; `targetClass` logged not enforced | **PR B** for summons/Npc-target zones |

## Not yet imported from aCis (future work)

- aCis `NoRestartZone` XML set (6× `space_of_dimension_*`) vs Mobius extended no-restart list in `zone-types.json`.