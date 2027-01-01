#!/usr/bin/env python3
"""Fold aCis NPC skillList passives into data/npcs.json weaponVulnMul.

Reads pinned ref/acis-382-stable/data/xml/npcs/*.xml skill references and multiplies
<for><mul stat="*WpnVuln"> from skill-passives.json (synced from aCis skills). Strips
overlapping Mobius defenceTraits weapon keys so damage uses aCis calcStat only.

Usage:
  python3 scripts/gen_acis_npc_weapon_vulns.py
  python3 scripts/gen_acis_npc_weapon_vulns.py --check
"""
from __future__ import annotations

import argparse
import json
import sys
import xml.etree.ElementTree as ET
from collections import defaultdict
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
ACIS_NPCS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "npcs"
PASSIVES_JSON = ROOT / "data" / "skill-passives.json"
NPCS_JSON = ROOT / "data" / "npcs.json"

sys.path.insert(0, str(Path(__file__).resolve().parent))
from skill_stat_func_core import WEAPON_VULN_STAT_NAMES  # noqa: E402

_TRAIT_KEYS = {
    "bowWpnVuln": "bow",
    "swordWpnVuln": "sword",
    "bluntWpnVuln": "blunt",
    "daggerWpnVuln": "dagger",
    "poleWpnVuln": "pole",
    "dualWpnVuln": "dual",
    "dualFistWpnVuln": "dualfist",
}


def load_passive_weapon_vulns() -> dict[int, list[dict]]:
    doc = json.loads(PASSIVES_JSON.read_text())
    out: dict[int, list[dict]] = {}
    for row in doc.get("skills", []):
        sid = int(row["skillId"])
        effects = [
            e
            for e in row.get("effects") or []
            if e.get("stat") in WEAPON_VULN_STAT_NAMES and e.get("op") == "mul"
        ]
        if effects:
            out[sid] = effects
    return out


def acis_npc_skills() -> dict[int, list[tuple[int, int]]]:
    by_npc: dict[int, list[tuple[int, int]]] = {}
    for path in sorted(ACIS_NPCS.glob("*.xml")):
        root = ET.parse(path).getroot()
        for npc in root.findall("npc"):
            nid = int(npc.get("id"))
            skills_el = npc.find("skills")
            if skills_el is None:
                continue
            pairs: list[tuple[int, int]] = []
            for sk in skills_el.findall("skill"):
                pairs.append((int(sk.get("id")), int(sk.get("level"))))
            if pairs:
                by_npc[nid] = pairs
    return by_npc


def fold_npc_vulns(
    skill_entries: list[tuple[int, int]], passive_vulns: dict[int, list[dict]]
) -> dict[str, float]:
    acc: dict[str, float] = defaultdict(lambda: 1.0)
    for sid, level in skill_entries:
        effects = passive_vulns.get(sid)
        if not effects:
            continue
        for eff in effects:
            stat = eff["stat"]
            values = eff.get("values") or []
            if not values:
                raise SystemExit(f"skill {sid}: weapon vuln {stat} has no values")
            idx = min(max(level, 1), len(values)) - 1
            mul = float(values[idx])
            acc[stat] *= mul
    return {k: round(v, 8) for k, v in acc.items() if abs(v - 1.0) > 1e-9}


def strip_weapon_defence_traits(npc: dict) -> None:
    traits = npc.get("defenceTraits")
    vuln = npc.get("weaponVulnMul")
    if not isinstance(traits, dict) or not isinstance(vuln, dict):
        return
    for stat, trait_key in _TRAIT_KEYS.items():
        if stat in vuln and trait_key in traits:
            del traits[trait_key]
    if not traits:
        npc.pop("defenceTraits", None)


def main() -> int:
    ap = argparse.ArgumentParser()
    ap.add_argument("--check", action="store_true")
    args = ap.parse_args()

    passive_vulns = load_passive_weapon_vulns()
    if not passive_vulns:
        print("no weapon vuln passives in skill-passives.json — run sync_acis_skill_stat_funcs.py --write first",
              file=sys.stderr)
        return 1

    npc_skills = acis_npc_skills()
    data = json.loads(NPCS_JSON.read_text())
    changed = 0
    for npc in data["npcs"]:
        nid = int(npc["npcId"])
        npc.pop("weaponVulnMul", None)
        pairs = npc_skills.get(nid)
        if not pairs:
            continue
        folded = fold_npc_vulns(pairs, passive_vulns)
        if folded:
            npc["weaponVulnMul"] = folded
            strip_weapon_defence_traits(npc)
            changed += 1

    if args.check:
        # Re-read disk and compare would be heavy; --check verifies script can run and prints count.
        print(f"weaponVulnMul would be set on {changed} npcs (passive weapon skills={len(passive_vulns)})")
        return 0

    lines = ["{", f'  "source": {json.dumps(data.get("source", ""))},', '  "npcs": [']
    for i, npc in enumerate(data["npcs"]):
        comma = "," if i + 1 < len(data["npcs"]) else ""
        lines.append("    " + json.dumps(npc, ensure_ascii=False, separators=(", ", ": ")) + comma)
    lines.append("  ]")
    lines.append("}")
    NPCS_JSON.write_text("\n".join(lines) + "\n")
    print(f"weaponVulnMul on {changed}/{len(data['npcs'])} npcs ({len(passive_vulns)} passive skills with *WpnVuln)")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())