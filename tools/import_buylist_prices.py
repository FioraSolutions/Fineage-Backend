#!/usr/bin/env python3
"""Pin data/buylists.json to the pinned Mobius CT 0 buylists and the item prices in data/items.json.

Mobius BuyListData: a product costs its XML `price`, or the item's reference price when the XML has none
(Product.getPrice); with CorrectPrices = True (General.ini) an explicit price below sellPrice (= reference
price / 2) on a list that names NPCs is raised to sellPrice. `count` / `restock_delay` map to count /
restockMinutes. Every list and every product of the XML must be in buylists.json with exactly that price;
the only products allowed to be absent are the entries tools/check_gm_shop_lists.py removes from the GM shop
(monster-only and Kamex developer items). data/buylist-gm-additions.json names the few extra GM-shop products that
are not in the XML (Mana Potion, Thief Key, Cursed Bone); they must be present at price 0.

Usage:
  python3 tools/import_buylist_prices.py <L2J_Mobius_CT_0_Interlude> [--write] [--allow-unpinned]
Default is --check: exit 1 and list every difference. --write corrects the prices and drops products the XML lacks (data/buylists.json).
"""
from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
sys.path.insert(0, str(REPO / "tools"))
import check_gm_shop_lists as gm  # noqa: E402
import mobius_pin  # noqa: E402

BUYLISTS_REL = "dist/game/data/buylists"
ITEMS_REL = "dist/game/data/stats/items"
ADDITIONS_JSON = REPO / "data" / "buylist-gm-additions.json"


def main(argv: list[str]) -> int:
    args = [a for a in argv if not a.startswith("--")]
    if len(args) != 1:
        print(__doc__)
        return 2
    root = Path(args[0])
    verified = mobius_pin.require_pinned_ct0(root / BUYLISTS_REL, BUYLISTS_REL, ITEMS_REL,
                                             allow_unpinned="--allow-unpinned" in argv)
    print(f"Mobius buylists: {verified}")
    items = {r["id"]: r for r in json.loads(gm.ITEMS_JSON.read_text(encoding="utf-8"))["items"]}
    buy = json.loads(gm.BUYLISTS_JSON.read_text(encoding="utf-8"))
    ours = {l["id"]: l for l in buy["lists"]}
    used, pet_list = gm.gm_lists()
    additions = {int(k): set(v) for k, v in json.loads(ADDITIONS_JSON.read_text(encoding="utf-8"))["lists"].items()}
    problems: list[str] = []
    seen_lists: set[int] = set()
    fixes = 0
    removed = 0
    for xml in sorted((root / BUYLISTS_REL).glob("*.xml")):
        list_id = int(xml.stem)
        seen_lists.add(list_id)
        doc = ET.parse(xml).getroot()
        names_npcs = doc.find("npcs") is not None
        row = ours.get(list_id)
        if row is None:
            problems.append(f"list {list_id}: missing from buylists.json")
            continue
        have = {p["id"]: p for p in row["items"]}
        wanted: set[int] = set()
        for item_id in sorted(additions.get(list_id, ())):
            wanted.add(item_id)
            product = have.get(item_id)
            if product is None:
                problems.append(f"list {list_id}: GM addition {item_id} missing from buylists.json")
            elif product["price"] != 0:
                problems.append(f"list {list_id}: GM addition {item_id} price {product['price']} != 0")
        for node in doc.iter("item"):
            item_id = int(node.get("id"))
            wanted.add(item_id)
            item = items.get(item_id)
            if item is None:
                problems.append(f"list {list_id}: item {item_id} is not in items.json")
                continue
            product = have.get(item_id)
            if product is None:
                reason = gm.unobtainable_reason(item, list_id, pet_list) if list_id in used else None
                if reason is None:
                    problems.append(f"list {list_id}: product {item_id} {item['name']!r} missing from buylists.json")
                continue
            reference = item.get("price", 0)
            price = int(node.get("price")) if node.get("price") is not None else reference
            if node.get("price") is not None and names_npcs and reference // 2 > price:
                price = reference // 2
            if product["price"] != price:
                problems.append(f"list {list_id}: {item_id} {item['name']!r} price {product['price']} != {price}")
                product["price"] = price
                fixes += 1
            count = int(node.get("count")) if node.get("count") is not None else None
            restock = int(node.get("restock_delay")) if node.get("restock_delay") is not None else None
            if product.get("count") != count or product.get("restockMinutes") != restock:
                problems.append(f"list {list_id}: {item_id} count/restock {product.get('count')}/{product.get('restockMinutes')}"
                                f" != {count}/{restock}")
        for item_id in list(have):
            if item_id not in wanted:
                problems.append(f"list {list_id}: product {item_id} is not in the XML list (removed by --write)")
                row["items"] = [p for p in row["items"] if p["id"] != item_id]
                removed += 1
    for list_id in ours:
        if list_id not in seen_lists:
            problems.append(f"list {list_id}: not in the pinned CT 0 buylists")
    print(f"{len(seen_lists)} lists; {len(problems)} differences ({fixes} price corrections, {removed} extra products)")
    if "--write" in argv:
        rest = [p for p in problems if " price " not in p and "removed by --write" not in p]
        if rest:
            raise SystemExit("--write only corrects prices and drops products the XML lacks; fix by hand:\n  " + "\n  ".join(rest[:30]))
        gm.BUYLISTS_JSON.write_text(json.dumps(buy, separators=(",", ":"), ensure_ascii=False) + "\n", encoding="utf-8")
        print("buylists.json rewritten")
        return 0
    for line in problems[:40]:
        print("  " + line)
    return 1 if problems else 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
