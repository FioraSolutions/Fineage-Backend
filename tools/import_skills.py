#!/usr/bin/env python3
"""Transcribe Mobius CT 0 Interlude skill templates and class skill trees into JSON.

Reads the Mobius datapack (not copied into this repo) and writes data/skills.json
and data/skill-trees.json. Values are transcribed. This script does not copy GPL source.

Mobius references (L2J_Mobius_CT_0_Interlude):
  dist/game/data/stats/skills/*.xml
  dist/game/data/stats/players/skillTrees/**/*.xml

Usage:
  python3 tools/import_skills.py /path/to/L2J_Mobius_CT_0_Interlude [--add-missing]

--add-missing keeps every row already in data/skills.json (other tools enrich those rows) and appends the
templates of referenced skills that are not there yet; data/skill-trees.json is left alone.
"""

from __future__ import annotations

import json
import re
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

# Skills the server casts on its own (not learned, not item skills): Mobius usercommandhandlers/Unstuck.
ZONE_CAST_SKILLS = {2099, 2100}

SKILL_DIR = Path("dist/game/data/stats/skills")
# Mobius moved the class trees from `data/skillTrees` to `data/stats/players/skillTrees`; both checkouts are
# in use (the pinned CT0 commit uses the older one), so accept either instead of refusing to run.
TREE_DIRS = (
    Path("dist/game/data/stats/players/skillTrees"),
    Path("dist/game/data/skillTrees"),
)


def local(tag: str) -> str:
    return tag.rsplit("}", 1)[-1]


def child_text(node: ET.Element, name: str) -> str | None:
    for item in node:
        if local(item.tag) == name:
            return (item.text or "").strip() or None
    return None


def set_value(node: ET.Element, name: str) -> str | None:
    """Read Mobius `<set name="hitTime" val="15000" />`.

    Most skill properties are `<set>` elements, not child elements. `child_text` alone therefore missed
    `hitTime`, `castRange`, `reuseDelay`, `operateType`, `targetType` and friends on every skill that uses the
    normal Mobius layout, which silently zeroed the cast times of item skills (the resurrection scrolls).
    """
    for item in node:
        if local(item.tag) == "set" and item.attrib.get("name") == name:
            return (item.attrib.get("val") or "").strip() or None
    return None


def skill_prop(node: ET.Element, name: str) -> str | None:
    """A skill property, whichever spelling the datapack uses (`<set>` first, then a child element)."""
    return set_value(node, name) or child_text(node, name)


def parse_table(node: ET.Element, name: str) -> list[str] | None:
    for item in node:
        if local(item.tag) == "table" and item.attrib.get("name") == name:
            text = (item.text or "").strip()
            if not text:
                return None
            return text.split()
    return None


def parse_num_list(values: list[str] | None, levels: int) -> list[int]:
    if not values:
        return [0] * levels
    if len(values) == 1:
        return [num(values[0])] * levels
    if len(values) != levels:
        raise SystemExit(f"table length {len(values)} != skill levels {levels}")
    return [num(v) for v in values]


def num(text: str) -> int:
    value = float(text)
    if not value:
        return 0
    return int(value) if value == int(value) else int(value + 0.5)


def parse_skill(node: ET.Element) -> dict | None:
    if local(node.tag) != "skill":
        return None
    skill_id = int(node.attrib["id"])
    levels = int(node.attrib.get("levels", "1"))
    name = node.attrib.get("name", f"Skill {skill_id}")

    mp = parse_num_list(parse_table(node, "#mpConsume"), levels)
    if not any(mp):
        single = child_text(node, "mpConsume")
        if single and not single.startswith("#"):
            mp = [num(single)] * levels

    power = parse_num_list(parse_table(node, "#power"), levels)
    if not any(power):
        single = child_text(node, "power")
        if single and not single.startswith("#"):
            power = [num(single)] * levels

    reuse = skill_prop(node, "reuseDelay")
    reuse_ms = int(reuse) if reuse and reuse.isdigit() else 0
    hit = skill_prop(node, "hitTime")
    hit_ms = int(hit) if hit and hit.isdigit() else 0
    cast = skill_prop(node, "castRange")
    if cast and cast.startswith("#"):
        table = parse_table(node, cast)
        cast_range = num(table[0]) if table else 40
    else:
        cast_range = int(cast) if cast and cast.isdigit() else 40

    operate = skill_prop(node, "operateType") or "A1"
    target = skill_prop(node, "targetType") or "ONE"
    passive = operate.upper().startswith("P")

    abnormal_levels = parse_num_list(parse_table(node, "#abnormalLevels"), levels)
    if not any(abnormal_levels):
        single = skill_prop(node, "abnormalLevel")
        if single and not single.startswith("#"):
            abnormal_levels = [num(single)] * levels
        else:
            abnormal_levels = [1] * levels

    abnormal_time = skill_prop(node, "abnormalTime")
    if abnormal_time and abnormal_time.isdigit():
        abnormal_time_seconds = int(abnormal_time)
    else:
        abnormal_time_seconds = 0

    is_debuff = (skill_prop(node, "isDebuff") or "").lower() == "true"
    abnormal_type = (skill_prop(node, "abnormalType") or "").strip()
    can_dispel = skill_prop(node, "canBeDispeled")
    if not can_dispel:
        for item in node:
            if local(item.tag) == "canBeDispeled":
                can_dispel = (item.text or "").strip()
                break

    level_rows = []
    for index in range(levels):
        level_rows.append(
            {
                "level": index + 1,
                "mpConsume": mp[index] if index < len(mp) else 0,
                "power": power[index] if index < len(power) else 0,
                "abnormalLevel": abnormal_levels[index] if index < len(abnormal_levels) else 1,
            }
        )

    row = {
        "skillId": skill_id,
        "name": name,
        "levels": levels,
        "passive": passive,
        "operateType": operate,
        "targetType": target,
        "castRange": cast_range,
        # hit/cool time: skills.json levelData only (#1276, sync_skill_defs_from_mobius.py --cast-times).
        "reuseDelayMs": reuse_ms,
        "levelData": level_rows,
    }
    if abnormal_time_seconds > 0:
        row["abnormalTimeSeconds"] = abnormal_time_seconds
    if is_debuff:
        row["isDebuff"] = True
    if abnormal_type:
        row["abnormalType"] = abnormal_type
    if (can_dispel or "").lower() == "false":
        row["canBeDispeled"] = False
    return row


def load_skill_templates(skills_root: Path) -> dict[int, dict]:
    templates: dict[int, dict] = {}
    for path in sorted(skills_root.glob("*.xml")):
        root = ET.parse(path).getroot()
        for node in root:
            row = parse_skill(node)
            if row:
                templates[row["skillId"]] = row
    return templates


def load_skill_trees(trees_root: Path) -> list[dict]:
    trees: list[dict] = []
    for path in sorted(trees_root.rglob("*.xml")):
        root = ET.parse(path).getroot()
        for node in root:
            if local(node.tag) != "skillTree":
                continue
            if "classId" not in node.attrib:
                continue
            class_id = int(node.attrib["classId"])
            entries: list[dict] = []
            for skill in node:
                if local(skill.tag) != "skill":
                    continue
                entry: dict = {
                    "skillId": int(skill.attrib["skillId"]),
                    "level": int(skill.attrib["skillLevel"]),
                    "getLevel": int(skill.attrib.get("getLevel", "1")),
                    "autoGet": skill.attrib.get("autoGet", "false").lower() == "true",
                    "learnedByNpc": skill.attrib.get("learnedByNpc", "false").lower() == "true",
                }
                sp = skill.attrib.get("levelUpSp")
                if sp and sp.isdigit():
                    entry["levelUpSp"] = int(sp)
                items: list[dict] = []
                for child in skill:
                    if local(child.tag) == "item" and child.attrib.get("id", "").isdigit():
                        items.append(
                            {
                                "itemId": int(child.attrib["id"]),
                                "count": int(child.attrib.get("count", "1") or 1),
                            }
                        )
                if items:
                    entry["requiredItems"] = items
                entries.append(entry)
            trees.append({"classId": class_id, "skills": entries})
    return trees


def main() -> None:
    args = sys.argv[1:]
    add_missing = "--add-missing" in args
    args = [a for a in args if a != "--add-missing"]
    if len(args) != 1:
        raise SystemExit("usage: import_skills.py <L2J_Mobius_CT_0_Interlude> [--add-missing]")
    root = Path(args[0]).resolve()
    skills_root = root / SKILL_DIR
    trees_root = next((root / candidate for candidate in TREE_DIRS if (root / candidate).is_dir()), None)
    if not skills_root.is_dir() or trees_root is None:
        expected = " or ".join(str(candidate) for candidate in TREE_DIRS)
        raise SystemExit(f"{root} is not an L2J_Mobius_CT_0_Interlude datapack root (no {expected})")

    templates = load_skill_templates(skills_root)
    trees = load_skill_trees(trees_root)

    referenced: set[int] = set()
    for tree in trees:
        for entry in tree["skills"]:
            referenced.add(entry["skillId"])

    repo = Path(__file__).resolve().parents[1]
    npc_ai = repo / "data" / "npc-ai-support.json"
    if npc_ai.is_file():
        support = json.loads(npc_ai.read_text())
        for npc in support.get("npcs") or []:
            for scope in ("heal", "buff", "debuff", "immobilize", "silence", "suicide"):
                for row in npc.get(scope) or []:
                    sid = row.get("id")
                    if isinstance(sid, int) and sid > 0:
                        referenced.add(sid)
                    elif isinstance(sid, str) and sid.isdigit():
                        referenced.add(int(sid))

    # Item skills (Scroll of Escape 2013 / Blessed SoE 2036, potions, ...): the zone casts the item's skill on use
    # (Mobius ItemSkills), so its template has to be in skills.json like any learnable skill.
    item_skills = repo / "data" / "item-skills.json"
    if item_skills.is_file():
        for item in json.loads(item_skills.read_text()).get("items") or []:
            for effect in item.get("effects") or []:
                sid = effect.get("skillId")
                if isinstance(sid, int) and 0 < sid < 10000:
                    referenced.add(sid)

    # #985 required-data: every other catalog that grants a skill by id must find its template here.
    def add_ids(node, keys):
        if isinstance(node, dict):
            for key in keys:
                value = node.get(key)
                if isinstance(value, int) and 0 < value < 10000:
                    referenced.add(value)
            for value in node.values():
                add_ids(value, keys)
        elif isinstance(node, list):
            for value in node:
                add_ids(value, keys)

    for name, root_key, keys in (
        ("item-equip-skills.json", "items", ("id",)),
        ("pledge-skills.json", "skills", ("skillId",)),
        ("herbs.json", "items", ("skillId",)),
        ("cursed-weapons.json", "blades", ("skillId",)),
        ("fishing.json", "skillTree", ("skillId",)),
        ("summon-actions.json", "actions", ("skillId",)),
    ):
        path = repo / "data" / name
        if path.is_file():
            rows = json.loads(path.read_text()).get(root_key) or []
            if name == "item-equip-skills.json":
                rows = [row.get("skills") or [] for row in rows]
            add_ids(rows, keys)
    summon_actions = repo / "data" / "summon-actions.json"
    if summon_actions.is_file():
        doc = json.loads(summon_actions.read_text())
        for names in (doc.get("npcParams") or {}).values():
            for pair in names.values():
                if isinstance(pair, list) and pair and isinstance(pair[0], int):
                    referenced.add(pair[0])
        for rows in (doc.get("petSkills") or {}).values():
            for pair in rows:
                if isinstance(pair, list) and pair and isinstance(pair[0], int):
                    referenced.add(pair[0])
        for sid in doc.get("hardcodedSkillIds") or []:
            if isinstance(sid, int) and sid > 0:
                referenced.add(sid)
    # Mobius itself points at templates it never defines (e.g. 3498 "Special Ability Light" on *-Light weapons).
    # Those are listed in data/required-data-registry.json knownAbsent with the reason; never import a guess.
    registry = json.loads((repo / "data" / "required-data-registry.json").read_text())
    for kind in registry.get("kinds") or []:
        if kind.get("id") == "skill":
            for row in kind.get("knownAbsent") or []:
                referenced.discard(int(row["key"]))

    # Skills the zone casts itself: Mobius Unstuck (/unstuck) casts 2099, and 2100 for a GM.
    referenced.update(ZONE_CAST_SKILLS)

    # Noble and hero trees have no classId (Mobius nobleSkillTree.xml / heroSkillTree.xml); their templates are still
    # needed because the zone grants them on noblesse (Block G1) and hero status (Block G2).
    for special in ("nobleSkillTree.xml", "heroSkillTree.xml"):
        path = trees_root / special
        if path.is_file():
            for node in ET.parse(path).getroot().iter():
                if local(node.tag) == "skill" and "skillId" in node.attrib:
                    referenced.add(int(node.attrib["skillId"]))

    missing = sorted(skill for skill in referenced if skill not in templates)
    if missing:
        raise SystemExit(f"missing skill templates for ids: {missing[:20]}")

    selected = [templates[sid] for sid in sorted(referenced)]

    data = repo / "data"
    if add_missing:
        skills_path = data / "skills.json"
        existing = json.loads(skills_path.read_text(encoding="utf-8"))
        have = {row["skillId"] for row in existing["skills"]}
        added = [row for row in selected if row["skillId"] not in have]
        existing["skills"] = sorted(existing["skills"] + added, key=lambda row: row["skillId"])
        skills_path.write_text(json.dumps(existing, indent=2) + "\n", encoding="utf-8")
        print(f"added {len(added)} skill templates to {skills_path}: {[row['skillId'] for row in added]}")
        return

    data.mkdir(exist_ok=True)

    skills_path = data / "skills.json"
    trees_path = data / "skill-trees.json"

    skills_path.write_text(
        json.dumps(
            {
                "reference": "Interlude skill templates transcribed from Mobius CT 0 Interlude dist/game/data/stats/skills. Original JSON, not a copy of the XML.",
                "skills": selected,
            },
            indent=2,
        )
        + "\n",
        encoding="utf-8",
    )
    trees_path.write_text(
        json.dumps(
            {
                "reference": "Class skill trees transcribed from Mobius dist/game/data/stats/players/skillTrees. Original JSON.",
                "trees": trees,
            },
            indent=2,
        )
        + "\n",
        encoding="utf-8",
    )
    print(f"wrote {skills_path} ({len(selected)} skills)")
    print(f"wrote {trees_path} ({len(trees)} class trees)")


if __name__ == "__main__":
    main()
