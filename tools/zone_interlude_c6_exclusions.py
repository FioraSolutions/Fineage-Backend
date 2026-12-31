#!/usr/bin/env python3
"""Zone row names excluded from Fineage Interlude C6 data (not in pinned aCis 382 zone XML).

Used by tools/import_zone_types.py when re-importing Mobius CT0 packs and documented in
ref/acis-382-stable/data/xml/zones/GAP-REPORT.md.
"""

from __future__ import annotations

POST_INTERLUDE_ZONE_NAMES: frozenset[str] = frozenset(
    [f"Den of Evil {i}" for i in range(1, 12)]
    + [f"Seed of Annihilation {i}" for i in range(1, 4)]
    + [f"godad_swamp_monster{i}" for i in range(1, 27)]
    + ["valakas_ground_zone"]
)


def is_excluded(name: str) -> bool:
    return name in POST_INTERLUDE_ZONE_NAMES