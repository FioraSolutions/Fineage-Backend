#!/usr/bin/env python3
"""Add Mobius CT_0_Interlude `hpConsume` to data/skills.json.

Mobius `Creature.checkDoCastConditions` refuses a cast with SysMsg 23 ("Not enough HP.") when the caster's
`currentHp <= skill.getHpConsume()`, and `useMagic` then pays the cost once at launch with
`_status.reduceHp(consumeHp, this, true)`. The value is per skill level: Body To Mind (1157) costs
131/209/280/318/366 HP for the 22/35/47/53/61 MP it restores.

Fineage parsed `mpConsume` but never read `hpConsume` at all, so Body To Mind only ever restored MP — the whole
skill was free. The datapack keeps the value either as a plain `val="131"` or as a `val="#hpConsume"` reference to a
`<table name="#hpConsume">` row, so both shapes are resolved here exactly like `itemConsumeId`.

Usage: import_skill_hp_consume.py <mobius dist/game/data/stats/skills dir>
"""
from __future__ import annotations

import json
import pathlib
import re
import sys


def num(text: str) -> int:
    value = float(text)
    return 0 if not value else int(value) if value == int(value) else int(value + 0.5)


def main() -> None:
    if len(sys.argv) != 2:
        raise SystemExit("usage: import_skill_hp_consume.py <mobius stats/skills dir>")
    src = pathlib.Path(sys.argv[1])
    raw_xml = re.sub(r"<!--.*?-->", "", "".join(p.read_text() for p in sorted(src.glob("*.xml"))), flags=re.S)
    bodies = {int(m.group(1)): m.group(0) for m in re.finditer(r'<skill id="(\d+)".*?</skill>', raw_xml, re.S)}

    path = pathlib.Path(__file__).resolve().parents[1] / "data" / "skills.json"
    raw = path.read_text(encoding="utf-8")
    data = json.loads(raw)
    indent = 1 if raw.startswith('{\n "') else 2

    def table(body: str, name: str) -> list[str] | None:
        m = re.search(r'<table name="%s">(.*?)</table>' % re.escape(name), body, re.S)
        if not m:
            return None
        values = m.group(1).split()
        return values or None

    def scalar(body: str, name: str) -> str | None:
        m = re.search(r'<set name="%s" val="([^"]+)"' % re.escape(name), body)
        if not m:
            return None
        value = m.group(1).strip()
        return value if value else None

    def per_level(body: str, name: str, levels: int) -> list[int]:
        value = scalar(body, name)
        if value is None:
            return [0] * levels
        # `val="#hpConsume"` resolves through the matching table; a plain number applies to every level.
        if value.startswith("#"):
            values = table(body, value) or table(body, "#" + name)
            if not values:
                raise SystemExit(f"{name} points at {value} but the table is missing")
        else:
            values = [value]
        if len(values) == 1:
            return [num(values[0])] * levels
        # Enchant tables carry extra rows past the base levels; the base rows come first.
        if len(values) < levels:
            raise SystemExit(f"{name} length {len(values)} != {levels} levels")
        return [num(v) for v in values[:levels]]

    skills = 0
    rows = 0
    for skill in data["skills"]:
        body = bodies.get(skill["skillId"], "")
        level_rows = skill.get("levelData") or []
        levels = len(level_rows)
        hp = per_level(body, "hpConsume", levels)
        if not any(hp):
            for row in level_rows:
                row.pop("hpConsume", None)
            continue
        for row, amount in zip(level_rows, hp):
            row["hpConsume"] = amount
            if amount > 0:
                rows += 1
        skills += 1

    path.write_text(json.dumps(data, indent=indent, ensure_ascii=False) + "\n", encoding="utf-8")
    print(f"hpConsume on {skills} skills ({rows} level rows) of {len(data['skills'])} skills")


if __name__ == "__main__":
    main()
