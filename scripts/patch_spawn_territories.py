#!/usr/bin/env python3
"""Attach Mobius/aCis territory polygons to existing data/spawns/*.json rows.

Rows imported by tools/import_region_spawns.py before FIN-1039 PR2 kept import-time
fixed coordinates only. This script matches those rows by (npcId, x, y, z) to the same
deterministic territory samples the importer used, and adds a ``territory`` object.
Fixed-coordinate NPC rows in the XML are left unchanged.

Usage:
  python3 scripts/patch_spawn_territories.py [--check] [/path/to/L2J_Mobius_CT_0_Interlude]
"""
from __future__ import annotations

import argparse
import json
import pathlib
import sys
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
TOOLS = ROOT / "tools"
if str(TOOLS) not in sys.path:
    sys.path.insert(0, str(TOOLS))

import import_region_spawns as irs  # noqa: E402

DEFAULT_MOBIUS = ROOT / ".cache/l2j-mobius/L2J_Mobius_CT_0_Interlude"
SPAWNS = ROOT / "data" / "spawns"

# Hand-maintained spawn maps not produced from per-region Mobius XML.
SKIP_MAP_IDS = {
    "elven_starting",
}

# Datapack drift vs current Mobius XML is allowed on most maps; these pins must match exactly.
PINNED_XML = (
    "TalkingIsland/TalkingIslandMonsters.xml",
    "Others/Gremlins.xml",
)


def mobius_root(explicit: pathlib.Path | None) -> pathlib.Path:
    if explicit is not None:
        return explicit
    if DEFAULT_MOBIUS.is_dir():
        return DEFAULT_MOBIUS
    raise SystemExit(
        f"Missing Mobius checkout: pass /path/to/L2J_Mobius_CT_0_Interlude or run scripts/fetch-mobius-interlude.sh"
    )


def load_catalog_filters(repo: pathlib.Path) -> tuple[set[int], dict[int, str], set[int]]:
    templates = irs.load_id_set(repo / "data" / "npcs.json", "npcs")
    npc_doc = json.loads((repo / "data" / "npcs.json").read_text(encoding="utf-8"))
    names = {int(row["npcId"]): (row.get("name") or "").strip() for row in npc_doc["npcs"]}
    bosses = irs.load_id_set(repo / "data" / "raidbosses.json", "bosses")
    return templates, names, bosses


def patch_map(
    map_path: pathlib.Path,
    tree: ET.Element,
    relative: str,
    filters: tuple[set[int], dict[int, str], set[int]],
    *,
    check: bool,
) -> tuple[int, list[str]]:
    templates, names, bosses = filters
    data = json.loads(map_path.read_text(encoding="utf-8"))
    rows = data.get("npcs") or []
    work_rows = rows
    if check:
        work_rows = [dict(row) for row in rows]
        for row in work_rows:
            row.pop("territory", None)
    else:
        for row in rows:
            row.pop("territory", None)
    patched, problems = irs.apply_territories_from_tree(
        relative,
        tree,
        work_rows,
        include_bosses=False,
        templates=templates,
        names=names,
        bosses=bosses,
        check_only=check,
    )
    if not check and patched:
        rel = map_path.stem
        comment = data.get("comment") or ""
        if "Territory rows store" not in comment:
            prefix = comment.split(". ", 1)[0] if comment.startswith("Mobius") else f"Fineage spawns/{rel}"
            data["comment"] = f"{prefix}. {irs.SPAWN_COMMENT_TAIL}"
        data["npcs"] = rows
        map_path.write_text(json.dumps(data, indent=2) + "\n", encoding="utf-8")
    return patched, problems


def run(mobius: pathlib.Path, *, check: bool) -> int:
    spawns_dir = mobius / "dist" / "game" / "data" / "spawns"
    if not spawns_dir.is_dir():
        raise SystemExit(f"{mobius} is not an L2J_Mobius_CT_0_Interlude datapack root")

    templates, names, bosses = load_catalog_filters(ROOT)
    total_patched = 0
    problems: list[str] = []
    filters = (templates, names, bosses)

    for path in sorted(spawns_dir.rglob("*.xml")):
        relative = path.relative_to(spawns_dir).as_posix()
        if "/" not in relative or relative in irs.SKIP_RELATIVE:
            continue
        map_id = irs.map_id_for(relative)
        if map_id in SKIP_MAP_IDS:
            continue
        map_path = SPAWNS / f"{map_id}.json"
        if not map_path.is_file():
            continue
        tree = ET.parse(path).getroot()
        patched, map_problems = patch_map(map_path, tree, relative, filters, check=check)
        total_patched += patched
        problems.extend(map_problems)

    if check:
        pinned_problems = [line for line in problems if line.split(" ", 1)[0] in PINNED_XML]
        if pinned_problems:
            print("\n".join(pinned_problems))
            raise SystemExit(1)
        if problems:
            print(
                f"territory patch: {len(problems)} mobius/xml groups do not match the current datapack "
                f"(drift allowed outside pinned maps); pinned maps ok"
            )
        else:
            print(f"territory patch check ok ({total_patched} territory mob rows accounted for)")
        return 0

    print(f"patched {total_patched} spawn rows with territory polygons")
    return 0


def main() -> None:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument(
        "mobius",
        nargs="?",
        type=pathlib.Path,
        help="Mobius CT 0 Interlude datapack root (defaults to .cache/l2j-mobius/...)",
    )
    parser.add_argument("--check", action="store_true", help="Exit 1 when any row still lacks territory")
    args = parser.parse_args()
    raise SystemExit(run(mobius_root(args.mobius), check=args.check))


if __name__ == "__main__":
    main()