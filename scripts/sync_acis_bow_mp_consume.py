#!/usr/bin/env python3
"""Set items.json mpConsume on bow weapons from aCis Interlude 382 item XML (mp_consume field).

Source: ref/acis-interlude-c6-pin.json svnRoot + aCis_datapack/data/xml/items/
"""
from __future__ import annotations

import json
import pathlib
import sys
import urllib.request
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
ITEMS = ROOT / "data" / "items.json"
FIXTURE = (
    ROOT
    / "tests"
    / "Fineage.Zone.Tests"
    / "Fixtures"
    / "acis-bow-mp-consume.json"
)
PIN = ROOT / "ref" / "acis-interlude-c6-pin.json"


def acis_bow_mp() -> dict[int, int]:
    pin = json.loads(PIN.read_text())
    base = pin["svnRoot"].rstrip("/") + "/aCis_datapack/data/xml/items/"
    out: dict[int, int] = {}
    for block in range(0, 10_000, 100):
        fn = f"{block:04d}-{block + 99:04d}.xml"
        try:
            data = urllib.request.urlopen(base + fn, timeout=20).read()
        except OSError:
            continue
        try:
            root = ET.fromstring(data)
        except ET.ParseError:
            continue
        for item in root.findall("item"):
            sets = {s.get("name"): s.get("val") for s in item.findall("set")}
            if sets.get("weapon_type") != "BOW":
                continue
            iid = int(item.get("id"))
            out[iid] = int(sets.get("mp_consume") or 0)
    return out


def main() -> int:
    pin = json.loads(PIN.read_text())
    oracle = acis_bow_mp()
    doc = json.loads(ITEMS.read_text())
    items = doc["items"]
    changed = 0
    missing = []
    for row in items:
        if row.get("weaponType") != "bow":
            continue
        iid = row["id"]
        if iid not in oracle:
            missing.append(iid)
            continue
        want = oracle[iid]
        if row.get("mpConsume") != want:
            row["mpConsume"] = want
            changed += 1
    if missing:
        print(f"warn: {len(missing)} Fineage bows missing in aCis XML:", missing[:10], file=sys.stderr)
    ITEMS.write_text(json.dumps(doc, indent=2, ensure_ascii=False) + "\n")
    FIXTURE.parent.mkdir(parents=True, exist_ok=True)
    FIXTURE.write_text(
        json.dumps(
            {
                "source": "aCis_382_LATEST_STABLE aCis_datapack/data/xml/items/ mp_consume",
                "svnRoot": pin["svnRoot"],
                "bows": {str(k): v for k, v in sorted(oracle.items())},
            },
            indent=2,
        )
        + "\n"
    )
    print(f"updated mpConsume on {changed} bow rows ({len(oracle)} aCis bow templates)")
    print(f"wrote {FIXTURE.relative_to(ROOT)}")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())