# Servitor beast-shot `<shots>` gaps (Mobius CT 0 Interlude)

Servitor templates in `data/summons.json` must have `ssCount` / `spsCount` in `data/npcs.json` transcribed
from Mobius `<shots soul="N" spirit="M"/>` (`scripts/gen_npc_beast_shot_counts.py`). When Mobius XML has no
`<shots>` on a summon npcId, runtime refuses beast shots (logs error, no consume). The generator exits
non-zero unless the npcId is listed below.

## aCis count comparison (Dec 2026)

The pinned aCis Interlude bundle in-repo (`ref/acis-interlude-c6-pin.json`) includes **skills XML** and
`Formulas.java` only. **There is no aCis NPC/pet XML in the repository**, so servitor/pet `ssCount` /
`spsCount` cannot be diffed against aCis files here. Counts are sourced from Mobius `<shots>` / pet level
stats via `gen_npc_beast_shot_counts.py` and `tools/import_summon_beast_shots.py`.

Mobius verification for the allowlisted npcIds below: each has **no** `<shots>` element in Mobius CT0
Interlude NPC stats (same as aCis-era gaps for Big Boom / early Kat templates / golems without shot tags).

## Missing `<shots>` in Mobius (allowlisted)

| npcId | Summon name (template) |
|------:|------------------------|
| 14702 | Big Boom |
| 14703 | Big Boom |
| 14704 | Big Boom |
| 14705 | Big Boom |
| 14706 | Big Boom |
| 14737 | Siege Golem |
| 14768 | Mechanic Golem |
| 14839 | Big Boom |
| 20150 | Kat the Cat |
| 20169 | Kat the Cat |
| 20241 | Kat the Cat |

Runtime and CI: **no** `ssCount`/`spsCount` on these rows in `data/npcs.json`; beast shot charge fails with a logged error.