#!/usr/bin/env python3
"""CI guard: ZoneRegen default bases match pinned aCis CreatureTemplate."""
from __future__ import annotations

import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ZONE_REGEN = ROOT / "src/Fineage.Zone/Combat/ZoneRegen.cs"


def main() -> int:
    text = ZONE_REGEN.read_text(encoding="utf-8")
    hp = re.search(r"DefaultBaseHpReg\s*=\s*([\d.]+)", text)
    mp = re.search(r"DefaultBaseMpReg\s*=\s*([\d.]+)", text)
    if not hp or not mp:
        print("check_acis_regen_formulas.py: missing DefaultBaseHpReg/DefaultBaseMpReg", file=sys.stderr)
        return 1
    if float(hp.group(1)) != 1.5 or float(mp.group(1)) != 0.9:
        print("check_acis_regen_formulas.py: base regen defaults diverge from aCis CreatureTemplate", file=sys.stderr)
        return 1
    print("check_acis_regen_formulas.py OK")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())