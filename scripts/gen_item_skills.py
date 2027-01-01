#!/usr/bin/env python3
"""Generate data/item-skills.json — what Mobius does when an EtcItem is used (handler ItemSkills).

Mobius UseItem: a non-equippable item goes through ItemHandler. For handler="ItemSkills" the handler casts every
<set name="item_skill"> reference (skillId-level) on the player and, when the cast succeeds, destroys one item.
This script flattens that chain into one semantic row per item so the zone can execute the effect without a full
skill engine (buff / healOverTime / heal / manaHeal / escape / teleport / dispel / restoration / recovery).

Only items present in data/items.json are emitted, and herbs (data/herbs.json, used on pickup, never in a bag) are
skipped because the pickup path already owns them.

Usage:
  gen_item_skills.py [mobius data dir] > data/item-skills.json
  gen_item_skills.py --merge-acis-overlay   # patch data/item-skills.json from ref/acis-382-stable overlay
"""
import glob, json, pathlib, sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
ACIS_SKILLS = ROOT / "ref/acis-382-stable/data/xml/skills"
ACIS_ITEMS = ROOT / "ref/acis-382-stable/data/xml/items"
MOBIUS = pathlib.Path(sys.argv[1]) if len(sys.argv) > 1 and not sys.argv[1].startswith("-") else ROOT / "ref/mobius-ct0-interlude/data"

items_by_id = {i["id"]: i for i in json.loads((ROOT / "data/items.json").read_text())["items"]}
herbs = set()
herb_path = ROOT / "data/herbs.json"
if herb_path.exists():
    herbs = {i["itemId"] for i in json.loads(herb_path.read_text())["items"]}

skills = {}
for f in sorted(glob.glob(str(MOBIUS / "stats/skills/**/*.xml"), recursive=True)):
    for sk in ET.parse(f).getroot():
        if sk.tag == "skill":
            skills[int(sk.get("id"))] = sk

# Effects the zone can execute today. Anything else is reported on stderr and left out of the row, so an item whose
# only skill is unsupported stays unusable instead of silently doing nothing.
SUPPORTED = {
    "Buff", "HealOverTime", "Heal", "ManaHeal", "HealPercent", "ManaHealPercent",
    "CpHeal", "CpHealPercent",
    "Escape", "Teleport", "DispelBySlot", "Restoration", "RestorationRandom", "Recovery",
    "Resurrection",
}


def table(sk, name):
    name = name.lstrip("#")
    for t in sk.findall("table"):
        if (t.get("name") or "").lstrip("#") == name:
            return t.text.split()
    return None


def at(values, level):
    if values is None or not values:
        return None
    return values[min(max(level, 1), len(values)) - 1]


def funcs(sk):
    """Flatten <for> children (Buff funcs directly under <for>, others under <effect>)."""
    out = []
    fr = sk.find("for")
    if fr is None:
        return out
    for node in fr:
        if node.tag == "effect":
            params = {}
            for p in node:
                if p.tag == "param":
                    params.update(p.attrib)
            out.append((node.get("name"), node, params))
        else:
            out.append((node.tag, node, {}))
    return out


def param_int(sk, params, level, default=0, attr="power"):
    """Reads <effect><param power="8"/> through the per-level table form power="#power"."""
    value = params.get(attr)
    if value is None:
        return default
    if value.startswith("#"):
        value = at(table(sk, value), level) or default
    try:
        return int(value)
    except (TypeError, ValueError):
        return default


def set_int(sk, sets, name, level, default=0):
    """<set name="abnormalLevel" val="#abnormalLevels"> resolves through the per-level table."""
    value = sets.get(name)
    if value is None:
        return default
    if value.startswith("#"):
        value = at(table(sk, value[1:]), level) or default
    try:
        return int(value)
    except (TypeError, ValueError):
        return default


def target_npc_type(sk):
    """Mobius <c><cond><target npcType="Pet"/></cond></c>: the one target restriction an item skill can carry here.

    2179 (Blessed Scroll of Resurrection for Pets) has it, 2014 / 2049 (the player scrolls) do not. Returned as the
    condition's own word ("Pet") so the runtime compares it against the target entity instead of a hardcoded item id.
    """
    for cond in sk.findall("cond"):
        for node in cond.iter():
            if node.tag == "target" and node.get("npcType"):
                return node.get("npcType")
    return None


def restoration_random_groups(sk, level):
    """Mobius <c>capsuled_items_skill</c> → <c>parseExtractableSkill</c> → <c>ExtractableProductItem</c> list.

    The table is <c>id,count,chance;id,count,chance;...</c>; a row may carry several id/count pairs before the
    trailing chance. Levels with their own table are selected by <c>level</c>; a single-row table applies to all.
    """
    value = None
    for s in sk.findall("set"):
        if s.get("name") == "capsuled_items_skill":
            value = s.get("val")
            break
    if not value:
        return None
    if value.startswith("#"):
        rows = table(sk, value)
        if not rows:
            return None
        # A per-level table has one row per level; Mobius reads the level's own row when it exists.
        value = at(rows, level) or rows[0]
    groups = []
    for prod_list in value.split(";"):
        parts = [p.strip() for p in prod_list.split(",") if p.strip()]
        if len(parts) < 3:
            continue
        chance = float(parts[-1])
        pairs = parts[:-1]
        items = []
        for i in range(0, len(pairs) - 1, 2):
            try:
                item_id, count = int(pairs[i]), int(pairs[i + 1])
            except ValueError:
                continue
            if item_id > 0 and count > 0:
                items.append({"itemId": item_id, "count": count})
        if items:
            groups.append({"chance": chance, "items": items})
    return groups or None


def load_acis_skills():
    skills = {}
    if not ACIS_SKILLS.is_dir():
        return skills
    for f in sorted(glob.glob(str(ACIS_SKILLS / "*.xml"))):
        for sk in ET.parse(f).getroot():
            if sk.tag == "skill":
                skills[int(sk.get("id"))] = sk
    return skills


def flatten(sk, skill_id, level, item_name):
    sets = {s.get("name"): s.get("val") for s in sk.findall("set")}
    duration = set_int(sk, sets, "abnormalTime", level)
    rows = []
    for name, node, params in funcs(sk):
        if name in ("add", "mul", "sub", "set", "div"):
            continue
        if name not in SUPPORTED:
            print(f"skip {item_name}: unsupported effect {name} (skill {skill_id})", file=sys.stderr)
            continue
        row = {"kind": None, "skillId": skill_id, "skillLevel": level, "name": sk.get("name")}
        if name == "Buff":
            row["kind"] = "buff"
            row["abnormalLevel"] = max(1, set_int(sk, sets, "abnormalLevel", level, 1))
            row["durationSeconds"] = duration or 1200
        elif name == "HealOverTime":
            row.update(kind="healOverTime", power=param_int(sk, params, level),
                       ticks=int(node.get("ticks", "1") or 1), durationSeconds=duration or 15)
        elif name in ("Heal", "ManaHeal", "HealPercent", "ManaHealPercent", "CpHeal", "CpHealPercent"):
            row.update(kind={
                "Heal": "heal", "ManaHeal": "manaHeal",
                "HealPercent": "healPercent", "ManaHealPercent": "manaHealPercent",
                "CpHeal": "cpHeal", "CpHealPercent": "cpHealPercent",
            }[name], power=param_int(sk, params, level))
        elif name == "Escape":
            kind = params.get("escapeType", "TOWN")
            if kind == "TOWN":
                row.update(kind="escapeTown")
            elif kind == "CLANHALL":
                row.update(kind="escapeClanHall")
            else:
                print(f"skip {item_name}: escape type {kind} (skill {skill_id})", file=sys.stderr)
                continue
        elif name == "Teleport":
            coords = []
            for axis in ("x", "y", "z"):
                value = params.get(axis)
                if value is None:
                    coords.append(None)
                elif value.startswith("#"):
                    item = at(table(sk, value), level)
                    coords.append(int(item) if item is not None else None)
                else:
                    coords.append(int(value))
            row.update(kind="teleport", x=coords[0], y=coords[1], z=coords[2])
        elif name == "DispelBySlot":
            slot, _, count = params.get("dispel", "").partition(",")
            row.update(kind="dispel", slot=slot.strip(), count=int(count or 1))
        elif name == "RestorationRandom":
            # Mobius RestorationRandom: the skill's capsuled_items_skill roulette, one group per chance slice.
            groups = restoration_random_groups(sk, level)
            if not groups:
                print(f"skip {item_name}: RestorationRandom without capsuled_items_skill "
                      f"(skill {skill_id})", file=sys.stderr)
                continue
            row.update(kind="restorationRandom", groups=groups)
        elif name == "Restoration":
            row.update(kind="restoration",
                       itemId=int(params.get("itemId", "0")), count=int(params.get("itemCount", "1")))
        elif name == "Recovery":
            row.update(kind="recovery")
        elif name == "Resurrection":
            # Mobius Resurrection effect: the item's skill targets a PC_BODY corpse and casts it with the skill's
            # own castRange / hitTime (2014: 400 / 15 s, 2049 and 2321: 400 / 3 s). power is the restore percentage.
            # 2179 (Blessed Scroll of Resurrection for Pets) adds <cond><target npcType="Pet"/>: it may only revive a
            # pet, so the row records that instead of letting the runtime guess from the selected target.
            row.update(kind="resurrection", castRange=set_int(sk, sets, "castRange", level),
                       power=param_int(sk, params, level),
                       targetNpcType=target_npc_type(sk))
        rows.append(row)
    # aCis-style potion skills (skillType COMBATPOINTHEAL, power in <set>) have no <effect> row.
    if not rows and sets.get("skillType") == "COMBATPOINTHEAL":
        power = set_int(sk, sets, "power", level, 0)
        if power > 0:
            rows.append({
                "kind": "cpHeal",
                "skillId": skill_id,
                "skillLevel": level,
                "name": sk.get("name"),
                "power": power,
            })
    return rows


def collect_item_skills(items_root, skills):
    out = []
    if not items_root.is_dir():
        return out
    for f in sorted(glob.glob(str(items_root / "*.xml"))):
        for item in ET.parse(f).getroot():
            if item.tag != "item":
                continue
            item_id = int(item.get("id"))
            if item_id not in items_by_id or item_id in herbs:
                continue
            sets = {s.get("name"): s.get("val") for s in item.findall("set")}
            if sets.get("handler") != "ItemSkills" or not sets.get("item_skill"):
                continue
            refs = []
            for part in sets["item_skill"].split(";"):
                part = part.strip()
                if not part:
                    continue
                sid, _, level = part.partition("-")
                refs.append((int(sid), int(level) if level else 1))
            name = item.get("name")
            effects = []
            for sid, level in refs:
                sk = skills.get(sid)
                if sk is None:
                    print(f"skip {name}: skill {sid} is not in the reference pack", file=sys.stderr)
                    continue
                effects.extend(flatten(sk, sid, level, name))
            if not effects:
                continue
            out.append({
                "itemId": item_id,
                "name": name,
                "etcType": sets.get("etcitem_type"),
                "reuseDelayMs": int(sets.get("reuse_delay", "0") or 0),
                "effects": effects,
            })
    return out


def merge_acis_overlay(items):
    """Overlay ref/acis-382-stable/data/xml/items into an existing item-skills items list."""
    overlay = collect_item_skills(ACIS_ITEMS, {**skills, **load_acis_skills()})
    if not overlay:
        return items
    by_id = {row["itemId"]: row for row in items}
    for row in overlay:
        by_id[row["itemId"]] = row
    return sorted(by_id.values(), key=lambda r: r["itemId"])


if __name__ == "__main__":
    if len(sys.argv) > 1 and sys.argv[1] == "--merge-acis-overlay":
        path = ROOT / "data/item-skills.json"
        doc = json.loads(path.read_text())
        doc["items"] = merge_acis_overlay(doc.get("items") or [])
        path.write_text(json.dumps(doc, indent=2, ensure_ascii=False) + "\n")
        print(f"merged aCis overlay into {path} ({len(doc['items'])} items)", file=sys.stderr)
        raise SystemExit(0)

    out = collect_item_skills(MOBIUS / "stats/items", skills)
    out = merge_acis_overlay(out)
    doc = {
        "reference": (
            "L2J Mobius CT0 Interlude: stats/items handler ItemSkills + item_skill, resolved against stats/skills "
            "(including skills/custom), plus ref/acis-382-stable/data/xml/items overlays (C6 CP potions). "
            "Effects are flattened to what the zone executes: buff, healOverTime, heal, manaHeal, cpHeal, "
            "escapeTown, escapeClanHall, teleport, dispel, restoration, recovery. Mobius UseItem consumes one item on success."
        ),
        "items": out,
    }
    print(json.dumps(doc, indent=2, ensure_ascii=False))
