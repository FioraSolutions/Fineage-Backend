#!/usr/bin/env python3
"""Set shadow:true on catalog rows that are aCis shadow rental weapons (name prefix in datapack).

Does not touch other transfer flags; hero/quest defaults are applied at catalog load.
Usage: sync_item_shadow_flags.py [--check]
"""
from __future__ import annotations

import json
import pathlib
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
ITEMS = ROOT / "data" / "items.json"
PREFIX = "Shadow Item:"


def main() -> int:
    check = "--check" in sys.argv
    data = json.loads(ITEMS.read_text(encoding="utf-8"))
    bad = []
    for row in data.get("items") or []:
        name = (row.get("name") or "").strip()
        if not name.startswith(PREFIX):
            continue
        if row.get("shadow") is not True:
            bad.append(row["id"])
            if not check:
                row["shadow"] = True
    if check and bad:
        print(f"items missing shadow:true: {len(bad)} (e.g. {bad[:5]})", file=sys.stderr)
        return 1
    if not check:
        ITEMS.write_text(json.dumps(data, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")
        print(f"shadow flags set: {len(bad)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())