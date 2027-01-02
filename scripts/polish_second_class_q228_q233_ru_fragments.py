#!/usr/bin/env python3
"""Apply shared Russian terminology fixes to Q228–Q233 translation fragments."""
from __future__ import annotations

import re
from pathlib import Path

FRAG_DIR = Path(__file__).resolve().parent / "_second_class_q228_q233_ru_fragments"

# Order matters: longer phrases first.
PHRASE_REPLACEMENTS: list[tuple[str, str]] = [
    ("Trials of the Summoner", "Испытание призывателя"),
    ("Trial of the Summoner", "Испытание призывателя"),
    ("Jewel of Aklantoth", "Камень Аклантота"),
    ("Trader Salient", "Торговец Салиент"),
    ("Talking Island", "Говорящий Остров"),
    ("Arcana Card", "карта Арканы"),
    ("Arcana Cards", "карты Арканы"),
    ("High Summoner", "Верховный призыватель"),
    ("Warcryer", "Воитель"),
    ("Summoner ", "призыватель "),
    (" Summoner", " призыватель"),
    ("Summoners", "призыватели"),
    ("Summoner", "призыватель"),
    ("Paagrio", "Паагрио"),
    ("Salient", "Салиент"),
    ("Carmoniell", "Кармонил"),
    ("Carmoniel", "Кармонил"),
    ("Almors", "Алмор"),
    ("Camoniell", "Камониэль"),
    ("Basillia", "Базилия"),
    ("Celestiel", "Селистиэль"),
    ("Brynthea", "Бринтея"),
    ("Belthus", "Белтус"),
    ("Galatea", "Галатея"),
    ("Tilfo", "Тилфо"),
    ("Zeruel", "Зеруэль"),
    ("Hermodt", "Хермодт"),
    ("Kakai", "Какай"),
    ("Hetsui", "Хестуи"),
    ("Castle", "Замок"),
    ("Town of Dion", "Город Дион"),
    ("Ivory Tower", "Башня Слоновой Кости"),
    ("Mystic", "Мистик"),
    ("Hestui", "Хестуи"),
    ("Tonar", "Тонар"),
    (" Lord ", " Лорд "),
    ("Chief ", "Вождь "),
]

SPACING_FIXES = [
    (re.compile(r"<font color=\"LEVEL\">\s+"), '<font color="LEVEL">'),
    (re.compile(r"\s+</font>"), "</font>"),
    (re.compile(r"  +"), " "),
]


def polish_text(text: str) -> str:
    out = text
    for old, new in PHRASE_REPLACEMENTS:
        out = out.replace(old, new)
    for pattern, repl in SPACING_FIXES:
        out = pattern.sub(repl, out)
    return out


def main() -> None:
    for path in sorted(FRAG_DIR.glob("*.py")):
        original = path.read_text(encoding="utf-8")
        updated = polish_text(original)
        if updated != original:
            path.write_text(updated, encoding="utf-8")
            print(f"polished {path.name}")


if __name__ == "__main__":
    main()