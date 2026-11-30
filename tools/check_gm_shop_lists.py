#!/usr/bin/env python3
"""GM shop (admin_gmshop, data/html/admin/gmstore/**) must only list items a player can own.

The GM shop pages are admin_buy buttons; every button opens a buy list from data/buylists.json. Mobius's own
lists also carry items that exist only for monsters and developer leftovers, which show up with the
`Mon/WEAPONS` placeholder icon or with test stats (Lance/Knife pAtk 30000, Bow attack range 5000):

  * forNpc    - Mobius `for_npc` (monster weapons, pet gear). Pet gear stays on the one page labelled "Pet Gear"
                (pets.htm); everywhere else it is removed.
  * temporary - Mobius XML comment "A temporary item for Kamex" (ids 1295-1332), kept as templates because Mobius
                has them, never listed.

Both flags are written to data/items.json by tools/import_item_stats.py.

Usage:
  python3 tools/check_gm_shop_lists.py [--write]
        default: exit 1 listing every offending list entry; --write removes them from data/buylists.json
  python3 tools/check_gm_shop_lists.py --client-root <l2-unity checkout>
        also verifies, for every item still in a GM list, that the original client item table (Weapongrp /
        Armorgrp / EtcItemgrp _interlude.txt, icon[0]) names an icon whose PNG exists under
        Assets/Resources/Data/SysTextures/Icon/. Exit 1 naming the item id and the expected path of each miss.
"""
from __future__ import annotations

import csv
import json
import re
import sys
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
ITEMS_JSON = REPO / "data" / "items.json"
BUYLISTS_JSON = REPO / "data" / "buylists.json"
GM_HTML = REPO / "data" / "html" / "admin"
ADMIN_BUY = re.compile(r"admin_buy\s+(\d+)", re.IGNORECASE)
PET_GEAR_BUTTON = re.compile(r'admin_buy\s+(\d+)"\s+value="Pet Gear"', re.IGNORECASE)
ICON_DIR = Path("Assets/Resources/Data/SysTextures/Icon")
META_DIR = Path("Assets/StreamingAssets/Data/Meta")


def gm_lists() -> tuple[set[int], int]:
    pages = [GM_HTML / "gmshops.htm", *sorted((GM_HTML / "gmstore").rglob("*.htm"))]
    texts = {p: p.read_text(encoding="utf-8") for p in pages}
    used = {int(m) for t in texts.values() for m in ADMIN_BUY.findall(t)}
    pet = [int(m) for t in texts.values() for m in PET_GEAR_BUTTON.findall(t)]
    if len(pet) != 1:
        raise SystemExit(f"expected exactly one 'Pet Gear' admin_buy button in the GM shop pages, found {pet}")
    return used, pet[0]


def unobtainable_reason(item: dict, list_id: int, pet_list: int) -> str | None:
    if item.get("temporary"):
        return "temporary"
    if item.get("forNpc") and list_id != pet_list:
        return "forNpc"
    return None


def offenders(items: dict[int, dict], lists: dict[int, dict], used: set[int], pet_list: int) -> list[tuple]:
    out = []
    for list_id in sorted(used):
        if list_id not in lists:
            raise SystemExit(f"GM shop page references admin_buy {list_id}, which is not in data/buylists.json")
        for entry in lists[list_id]["items"]:
            item = items.get(entry["id"])
            if item is None:
                raise SystemExit(f"buy list {list_id} lists item {entry['id']}, which is not in data/items.json")
            reason = unobtainable_reason(item, list_id, pet_list)
            if reason:
                out.append((list_id, item["id"], item["name"], reason))
    return out


def client_icon_errors(client_root: Path, items: dict[int, dict], lists: dict[int, dict], used: set[int]) -> list[str]:
    def table(name: str) -> dict[int, dict]:
        path = client_root / META_DIR / name
        rows = list(csv.reader(path.open(encoding="utf-8-sig"), delimiter="\t", quoting=csv.QUOTE_NONE))
        head = rows[0]
        return {int(r[1]): dict(zip(head, r)) for r in rows[1:] if len(r) > 5 and r[1].isdigit()}

    # The client keeps shields in Weapongrp, so weapons and armor both look in the two gear tables.
    weapons, armors = table("Weapongrp_interlude.txt"), table("Armorgrp_interlude.txt")
    grp = {"weapon": {**armors, **weapons}, "armor": {**weapons, **armors}, "etc": table("EtcItemgrp_interlude.txt")}
    icons = {p.name.lower() for p in (client_root / ICON_DIR).glob("*.png")}
    errors = []
    for item_id in sorted({e["id"] for l in used for e in lists[l]["items"]}):
        item = items[item_id]
        row = grp[item["kind"]].get(item_id)
        if row is None:
            errors.append(f"item {item_id} {item['name']!r}: no row in the client {item['kind']} table")
            continue
        icon = row["icon[0]"]
        if not icon:
            errors.append(f"item {item_id} {item['name']!r}: client table has no icon[0]")
            continue
        expected = ICON_DIR / (icon.replace("icon.", "", 1) + ".png")
        if expected.name.lower() not in icons:
            errors.append(f"item {item_id} {item['name']!r}: icon {icon} expected at {expected}")
    return errors


def main(argv: list[str]) -> int:
    client_root = Path(argv[argv.index("--client-root") + 1]) if "--client-root" in argv else None
    items = {r["id"]: r for r in json.loads(ITEMS_JSON.read_text(encoding="utf-8"))["items"]}
    buy = json.loads(BUYLISTS_JSON.read_text(encoding="utf-8"))
    lists = {l["id"]: l for l in buy["lists"]}
    used, pet_list = gm_lists()
    bad = offenders(items, lists, used, pet_list)
    by_reason: dict[str, int] = {}
    for _, _, _, reason in bad:
        by_reason[reason] = by_reason.get(reason, 0) + 1
    print(f"GM shop lists {len(used)} (pet gear page = list {pet_list}); unobtainable entries {len(bad)} {by_reason}")
    if "--write" in argv:
        drop = {(l, i) for l, i, _, _ in bad}
        for list_id in {l for l, _ in drop}:
            kept = [e for e in lists[list_id]["items"] if (list_id, e["id"]) not in drop]
            if not kept:
                raise SystemExit(f"list {list_id} would become empty; remove its GM shop page button first")
            lists[list_id]["items"] = kept
        BUYLISTS_JSON.write_text(json.dumps(buy, separators=(",", ":"), ensure_ascii=False) + "\n", encoding="utf-8")
        print(f"removed {len(bad)} entries from data/buylists.json")
        bad = []
    for list_id, item_id, name, reason in bad[:60]:
        print(f"  list {list_id}: item {item_id} {name!r} is {reason}")
    failed = bool(bad)
    if client_root is not None:
        errors = client_icon_errors(client_root, items, lists, used)
        print(f"client icons: {len(errors)} missing")
        for line in errors:
            print("  " + line)
        failed = failed or bool(errors)
    return 1 if failed else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
