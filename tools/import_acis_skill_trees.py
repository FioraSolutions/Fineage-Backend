#!/usr/bin/env python3
"""Merge pinned aCis Interlude C6 class skill trees into data/skill-trees.json.

Source: ref/acis-382-stable/data/xml/classes/*.xml (<skill id lvl cost minLvl/> per <class>).

Rows present in the committed skill-trees.json but absent from aCis are preserved so
characters who already learned those skills are not invalidated by catalog-only updates.

Usage:
  python3 tools/import_acis_skill_trees.py
  python3 tools/import_acis_skill_trees.py --check   # exit 1 if JSON drifts from pin+preserve merge
"""

from __future__ import annotations

import json
import sys
import xml.etree.ElementTree as ET
from pathlib import Path

REPO = Path(__file__).resolve().parents[1]
CLASSES_DIR = REPO / "ref" / "acis-382-stable" / "data" / "xml" / "classes"
SKILL_TREES = REPO / "data" / "skill-trees.json"


def parse_acis_class_trees() -> dict[int, list[dict]]:
    trees: dict[int, list[dict]] = {}
    if not CLASSES_DIR.is_dir():
        raise SystemExit(f"missing aCis classes directory: {CLASSES_DIR}")
    for path in sorted(CLASSES_DIR.glob("*.xml")):
        root = ET.parse(path).getroot()
        for cls in root.findall("class"):
            class_id: int | None = None
            for node in cls.findall("set"):
                if "id" in node.attrib:
                    class_id = int(node.attrib["id"])
                    break
            if class_id is None:
                continue
            skills_parent = cls.find("skills")
            if skills_parent is None:
                trees[class_id] = []
                continue
            entries: list[dict] = []
            for row in skills_parent.findall("skill"):
                skill_id = int(row.attrib["id"])
                level = int(row.attrib["lvl"])
                cost = int(row.attrib.get("cost", "0"))
                min_lvl = int(row.attrib["minLvl"])
                auto_get = cost == 0
                entry: dict = {
                    "skillId": skill_id,
                    "level": level,
                    "getLevel": min_lvl,
                    "autoGet": auto_get,
                    "learnedByNpc": not auto_get,
                    "levelUpSp": cost,
                }
                entries.append(entry)
            entries.sort(key=lambda e: (e["skillId"], e["level"]))
            trees[class_id] = entries
    if len(trees) < 80:
        raise SystemExit(f"expected dozens of aCis class trees, got {len(trees)}")
    return trees


def load_existing_trees() -> dict[int, dict[tuple[int, int], dict]]:
    if not SKILL_TREES.is_file():
        return {}
    data = json.loads(SKILL_TREES.read_text(encoding="utf-8"))
    by_class: dict[int, dict[tuple[int, int], dict]] = {}
    for tree in data.get("trees") or []:
        cid = int(tree["classId"])
        rows: dict[tuple[int, int], dict] = {}
        for entry in tree.get("skills") or []:
            key = (int(entry["skillId"]), int(entry["level"]))
            rows[key] = entry
        by_class[cid] = rows
    return by_class


def merge_trees(
    acis: dict[int, list[dict]], existing: dict[int, dict[tuple[int, int], dict]]
) -> tuple[list[dict], list[tuple[int, int, int]], list[tuple[int, int, int]]]:
    """Returns (trees list, missing-from-existing keys, extra-preserved keys)."""
    all_class_ids = sorted(set(acis) | set(existing))
    merged_trees: list[dict] = []
    missing: list[tuple[int, int, int]] = []
    extra: list[tuple[int, int, int]] = []

    for class_id in all_class_ids:
        acis_rows = {(e["skillId"], e["level"]): e for e in acis.get(class_id, [])}
        old_rows = existing.get(class_id, {})
        combined: dict[tuple[int, int], dict] = dict(acis_rows)
        for key, row in old_rows.items():
            if key in acis_rows:
                continue
            combined[key] = row
            extra.append((class_id, key[0], key[1]))
        for key in acis_rows:
            if key not in old_rows:
                missing.append((class_id, key[0], key[1]))
        skills = [combined[k] for k in sorted(combined)]
        merged_trees.append({"classId": class_id, "skills": skills})

    return merged_trees, missing, extra


def build_document(trees: list[dict]) -> dict:
    return {
        "reference": (
            "Class skill trees from pinned aCis ref/acis-382-stable/data/xml/classes/*.xml "
            "(skill id/lvl/cost/minLvl). Rows absent from aCis but kept from the prior catalog "
            "are unchanged so existing character skills stay valid. Import: tools/import_acis_skill_trees.py."
        ),
        "trees": trees,
    }


def canonical_json(doc: dict) -> str:
    return json.dumps(doc, indent=2, ensure_ascii=False) + "\n"


def main() -> None:
    check = "--check" in sys.argv
    acis = parse_acis_class_trees()
    existing = load_existing_trees()
    merged, _, _ = merge_trees(acis, existing)
    doc = build_document(merged)
    text = canonical_json(doc)

    if check:
        if not SKILL_TREES.is_file():
            print("data/skill-trees.json missing", file=sys.stderr)
            raise SystemExit(1)
        if SKILL_TREES.read_text(encoding="utf-8") != text:
            print("data/skill-trees.json drifts from aCis class XML merge", file=sys.stderr)
            print("run: python3 tools/import_acis_skill_trees.py", file=sys.stderr)
            raise SystemExit(1)
        print("aCis class skill trees match pin (with preserved extras)")
        return

    SKILL_TREES.write_text(text, encoding="utf-8")
    acis_keys = sum(len(v) for v in acis.values())
    print(f"wrote {SKILL_TREES} ({len(merged)} classes, {acis_keys} aCis rows, file {SKILL_TREES.stat().st_size} bytes)")


if __name__ == "__main__":
    main()