#!/usr/bin/env python3
"""FIN-1041 PR1: align data/pets.json level rows and data/summons.json expPenalty with pinned aCis XML."""
import json
import pathlib
import re
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parent.parent
ACIS_SKILLS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "skills"
ACIS_NPCS = ROOT / "ref" / "acis-382-stable" / "data" / "xml" / "npcs"


def acis_summon_exp_penalty(skill_id: int) -> float | None:
    for path in ACIS_SKILLS.glob("*.xml"):
        tree = ET.parse(path)
        for skill in tree.getroot().findall("skill"):
            if int(skill.get("id", "0")) != skill_id:
                continue
            for set_el in skill.findall("set"):
                if set_el.get("name") == "expPenalty":
                    return float(set_el.get("val", "0"))
    return None


def sync_summons():
    path = ROOT / "data" / "summons.json"
    doc = json.loads(path.read_text(encoding="utf-8"))
    changed = 0
    for summon in doc["summons"]:
        sid = summon["skillId"]
        penalty = acis_summon_exp_penalty(sid)
        for row in summon["levels"]:
            if penalty is None:
                row.setdefault("expPenalty", 1.0 - float(row.get("expMultiplier", 1.0)))
                continue
            if row.get("expPenalty") != penalty:
                row["expPenalty"] = penalty
                changed += 1
            # Keep expMultiplier for older readers until removed; mirrors Mobius (1 - penalty).
            want_mul = round(1.0 - penalty, 4)
            if row.get("expMultiplier") != want_mul:
                row["expMultiplier"] = want_mul
    path.write_text(json.dumps(doc, indent=1) + "\n", encoding="utf-8")
    print("summons expPenalty rows touched:", changed)


def parse_pet_npc(npc_id: int) -> dict[int, dict] | None:
    for path in ACIS_NPCS.glob("*.xml"):
        text = path.read_text(encoding="utf-8")
        m = re.search(rf'<npc id="{npc_id}"[^>]*>.*?</npc>', text, re.S)
        if not m:
            continue
        block = m.group(0)
        petdata = re.search(r"<petdata[^>]*>(.*?)</petdata>", block, re.S)
        if not petdata:
            return None
        levels = {}
        for stat in re.finditer(r'<stat level="(\d+)"([^/]*)/>', petdata.group(1)):
            lv = int(stat.group(1))
            attrs = dict(re.findall(r'(\w+)="([^"]*)"', stat.group(2)))
            levels[lv] = attrs
        return levels
    return None


def fnum(raw: str, digits: int = 4) -> float:
    return round(float(raw), digits)


def sync_pets():
    path = ROOT / "data" / "pets.json"
    doc = json.loads(path.read_text(encoding="utf-8"))
    changed_pets = 0
    for pet in doc["pets"]:
        acis = parse_pet_npc(pet["npcId"])
        if not acis:
            print("warn: no aCis petdata for npc", pet["npcId"])
            continue
        before = len(pet["levels"])
        pet["levels"] = [row for row in pet["levels"] if row["level"] in acis]
        if len(pet["levels"]) != before:
            changed_pets += before - len(pet["levels"])
        for row in pet["levels"]:
            src = acis.get(row["level"])
            if not src:
                continue
            new = {
                "exp": int(src["exp"]),
                "expType": int(src["expType"]),
                "maxMeal": int(src["maxMeal"]),
                "mealBattle": int(src["mealInBattle"]),
                "mealNormal": int(src["mealInNormal"]),
                "hp": fnum(src["hp"]),
                "mp": fnum(src["mp"]),
                "pAtk": fnum(src["pAtk"]),
                "pDef": fnum(src["pDef"]),
                "mAtk": fnum(src["mAtk"]),
                "mDef": fnum(src["mDef"]),
                "hpRegen": fnum(src["hpRegen"]),
                "mpRegen": fnum(src["mpRegen"]),
                "ssCount": int(src.get("ssCount", "0")),
                "spsCount": int(src.get("spsCount", "0")),
            }
            row.pop("ownerExpTaken", None)
            if any(row.get(k) != v for k, v in new.items()):
                row.update(new)
                changed_pets += 1
    path.write_text(json.dumps(doc, indent=1) + "\n", encoding="utf-8")
    print("pets.json level fields updated:", changed_pets)


if __name__ == "__main__":
    sync_summons()
    sync_pets()