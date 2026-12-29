# Servitor beast-shot `<shots>` gaps (Mobius CT 0 Interlude)

Servitor templates in `data/summons.json` must have `ssCount` / `spsCount` in `data/npcs.json` transcribed
from Mobius `<shots soul="N" spirit="M"/>` (`scripts/gen_npc_beast_shot_counts.py`). When Mobius XML has no
`<shots>` on a summon npcId, runtime refuses beast shots (logs error, no consume). The generator exits
non-zero unless the npcId is listed below.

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

Parity reference: L2J Mobius CT 0 Interlude at `PINNED_MOBIUS_COMMIT` (same catalog aCis Interlude C6
uses for servitor shot counts). No separate aCis binary dump is kept in-repo.