#!/usr/bin/env python3
"""PR B2 one-shot: remove audit migrate_to_rolling_in_pr_b2 skills from guaranteed -1 registry.

Idempotent when re-run (pinned set already migrated). Kept for reproducing data/skills.json history;
normal CI uses sync_acis_debuff_land_meta.py --check instead.
"""
from __future__ import annotations

import json
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
AUDIT = ROOT / "data/debuff-land-rate-acis-audit.json"
GUARANTEED = ROOT / "data/debuff-land-rate-guaranteed.json"
SKILLS = ROOT / "data/skills.json"


def main() -> int:
    audit = json.loads(AUDIT.read_text())
    migrate = {
        int(sid)
        for sid, row in audit.get("entries", {}).items()
        if row.get("recommendation") == "migrate_to_rolling_in_pr_b2"
    }
    guaranteed = json.loads(GUARANTEED.read_text())
    pinned = set(guaranteed.get("minusOneSkillIds", []))
    new_pinned = sorted(pinned - migrate)
    guaranteed["minusOneSkillIds"] = new_pinned
    sources = guaranteed.get("sources", {})
    for sid in migrate:
        sources.pop(str(sid), None)
    guaranteed["sources"] = sources
    GUARANTEED.write_text(json.dumps(guaranteed, indent=2) + "\n")

    catalog = json.loads(SKILLS.read_text())
    for row in catalog.get("skills", []):
        sid = int(row.get("skillId", 0))
        if sid not in migrate:
            continue
        power = row.get("effectPower")
        if isinstance(power, list):
            power = power[0] if power else None
        if power is not None and int(power) > 0:
            row["activateRate"] = int(power)
    SKILLS.write_text(json.dumps(catalog, indent=2) + "\n")
    print(f"migrated {len(migrate)} skills; minusOne now {len(new_pinned)} entries")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())