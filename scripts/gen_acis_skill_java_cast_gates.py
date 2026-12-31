#!/usr/bin/env python3
"""Emit data/acis-skill-java-cast-gates.json from pinned aCis skill XML.

Gates live in aCis Java checkCondition / target type, not in ``<cond>``. Fineage applies them at cast time
when ``castCondition`` is absent (PR A #1622).
"""
from __future__ import annotations

import json
import xml.etree.ElementTree as ET
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
DEFAULT_ACIS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "skills"
OUT = ROOT / "data" / "acis-skill-java-cast-gates.json"


def main() -> None:
    skills_dir = DEFAULT_ACIS
    if not skills_dir.is_dir():
        raise SystemExit(f"aCis skills dir not found: {skills_dir}")

    undead: list[int] = []
    aura_undead: list[int] = []
    for path in sorted(skills_dir.glob("*.xml")):
        for sk in ET.parse(path).getroot():
            if sk.tag != "skill":
                continue
            sid = int(sk.get("id", "0"))
            for node in sk:
                if node.tag != "set" or node.get("name") != "target":
                    continue
                val = (node.get("val") or "").strip()
                if val == "TARGET_UNDEAD":
                    undead.append(sid)
                elif val == "TARGET_AURA_UNDEAD":
                    aura_undead.append(sid)

    payload = {
        "generated": True,
        "source": "ref/acis-382-stable/data/xml/skills",
        "undeadTargetSkillIds": sorted(undead),
        "auraUndeadTargetSkillIds": sorted(aura_undead),
    }
    OUT.write_text(json.dumps(payload, indent=2) + "\n")
    print(
        f"aCis Java cast gates: undead={len(undead)} auraUndead={len(aura_undead)} → {OUT.name}"
    )


if __name__ == "__main__":
    main()