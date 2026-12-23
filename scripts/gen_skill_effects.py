#!/usr/bin/env python3
"""Extract Mobius skill <effect> rows into data/skill-effects.json.

Used to route A1 skills that are not heals/nukes (DispelByCategory, MagicalAttackMp, …).
Also patches skills.json reuseDelayMs from Mobius when present.

Usage: gen_skill_effects.py <mobius dist/game/data/stats/skills dir>
"""
import json, sys, pathlib, xml.etree.ElementTree as ET

sys.path.insert(0, str(pathlib.Path(__file__).resolve().parent))
import mobius_pin  # noqa: E402

if len(sys.argv) < 2:
    raise SystemExit("usage: gen_skill_effects.py <mobius dist/game/data/stats/skills dir>")
src = pathlib.Path(sys.argv[1])
mobius_pin.require_pinned_ct0(src, "dist/game/data/stats/skills")

root = pathlib.Path(__file__).resolve().parent.parent
skills_path = root / "data" / "skills.json"
out_path = root / "data" / "skill-effects.json"

effects_by_id = {}
reuse_by_id = {}
for f in sorted(src.glob("*.xml")):
    for sk in ET.parse(f).getroot().iter("skill"):
        sid = int(sk.get("id"))
        for s in sk.findall("set"):
            if s.get("name") == "reuseDelay":
                try:
                    reuse_by_id[sid] = int(s.get("val"))
                except (TypeError, ValueError):
                    pass
        rows = []
        # Base blocks only: <for> plus the conditional blocks Mobius actually raises (channeling / self / start / end).
        # enchant1for/enchant2for repeat the same effect with enchant values, so a consumer would tick/drain the same
        # effect several times per period (Vicious Stance 312 lists MpConsumePerLevel three times) and duplicate rows
        # would also be emitted for plain skills (Buff twice).
        # Mobius DocumentSkill maps each block to an EffectScope (GENERAL=self? no: <for>, CHANNELING, SELF,
        # START, END) and Skill.activateSkill applies GENERAL on the target, SELF on the caster. Rows keep that
        # scope so a combat skill carrying a self effect (Sonic Rage 345: PhysicalAttack on the victim,
        # FocusEnergy on the caster) is not flattened into one undifferentiated row list.
        blocks = (("GENERAL", sk.find("for")), ("CHANNELING", sk.find("channelingEffects")),
                  ("SELF", sk.find("selfEffects")), ("START", sk.find("startEffects")),
                  ("END", sk.find("endEffects")))
        effects = []
        for scope, block in blocks:
            if block is not None:
                for e in block.iter("effect"):
                    effects.append((scope, e))
        # Mobius per-level tables: <table name="#dispelAbnormals">POISON,3 POISON,7</table> is one dispel list per level.
        tables = {}
        for t in sk.findall("table"):
            if t.get("name"):
                tables[t.get("name")] = (t.text or "").split()
        for scope, e in effects:
            name = (e.get("name") or "").strip()
            if not name:
                continue
            row = {"name": name, "scope": scope}
            for p in e.findall("param"):
                # Mobius uses either name=/val= or bare attrs (slot/rate/max/dispel).
                pname = p.get("name")
                pval = p.get("val")
                if pname and pval is not None:
                    row[pname] = pval
                for attr, val in p.attrib.items():
                    if attr in ("name", "val"):
                        continue
                    # Only dispel reads per-level tables; other params (#amount, #power) resolve in skills.json.
                    row[attr] = tables[val] if attr == "dispel" and val in tables else val
            # Also copy effect element attrs except name.
            for attr, val in e.attrib.items():
                if attr != "name" and attr not in row:
                    row[attr] = val
            rows.append(row)
        if rows:
            effects_by_id[sid] = rows

skills_raw = skills_path.read_text()
skills_data = json.loads(skills_raw)
indent = 1 if skills_raw.startswith("{\n \"") else 2
reuse_patched = 0
for s in skills_data["skills"]:
    sid = s["skillId"]
    if sid in reuse_by_id and s.get("reuseDelayMs") != reuse_by_id[sid]:
        s["reuseDelayMs"] = reuse_by_id[sid]
        reuse_patched += 1

skills_path.write_text(json.dumps(skills_data, indent=indent, ensure_ascii=False) + "\n")

out = {"skills": []}
for sid in sorted(effects_by_id):
    out["skills"].append({"skillId": sid, "effects": effects_by_id[sid]})
out_path.write_text(json.dumps(out, indent=2, ensure_ascii=False) + "\n")

# Summary of routing-critical effects
from collections import Counter
c = Counter()
for rows in effects_by_id.values():
    for r in rows:
        c[r["name"]] += 1
print(f"skill-effects.json: {len(effects_by_id)} skills, reuseDelay patched={reuse_patched}")
print("top:", c.most_common(15))
print("286 in output:", 286 in effects_by_id, effects_by_id.get(286))
cancel = effects_by_id.get(1056)
burn = effects_by_id.get(1398)
print("1056", cancel)
print("1398", burn)