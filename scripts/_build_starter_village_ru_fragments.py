#!/usr/bin/env python3
"""Build _starter_village_ru_fragments/*.py from English quest HTML (Alibaba translate + glossary)."""
from __future__ import annotations

import json
import re
import time
from pathlib import Path

import translators as ts

QUEST_FOLDERS = [
    "00009_into_the_city_of_humans",
    "00010_into_the_world",
    "00102_sea_of_spores_fever",
    "00103_spirit_of_craftsman",
    "00106_forgotten_truth",
    "00108_jumble_tumble_diamond_fuss",
    "00259_request_from_the_farm_owner",
    "00264_keen_claws",
    "00266_pleas_of_pixies",
    "00267_wrath_of_verdure",
    "00272_wrath_of_ancestors",
    "00274_skirmish_with_the_werewolves",
    "00275_dark_winged_spies",
    "00276_totem_of_the_hestui",
    "00277_gatekeeper_s_offering",
    "00292_brigands_sweep",
    "00293_the_hidden_veins",
    "00294_covert_business",
    "00295_dreaming_of_the_skies",
    "00296_tarantula_s_spider_silk",
    "00297_gatekeeper_s_favor",
    "00298_lizardmen_s_conspiracy",
    "00299_gather_ingredients_for_pie",
]

TOKEN_RE = re.compile(r"(<[^>]+>|[^<]+)")
_ACTION_RE = re.compile(r'action="([^"]*)"')
_PLACEHOLDER_RE = re.compile(r"%[^%]+%")

GLOSSARY_ORDERED: list[tuple[str, str]] = [
    ("Scroll of Escape to the Town of Giran", "Свиток возвращения в город Гиран"),
    ("Traveler's Mark", "Знак путешественника"),
    ("Floating Stones", "левитирующие камни"),
    ("Floating Stone", "левитирующий камень"),
    ("Magical Weaver", "магический ткач"),
    ("Magical Weavers", "магических ткачей"),
    ("Gatekeeper Tamil", "Хранитель врат Тамил"),
    ("Starstones", "звёздные камни"),
    ("starstones", "звёздные камни"),
    ("Wolf Claws", "волчьи когти"),
    ("Gludio", "Глудио"),
    ("Gludin", "Глудин"),
    ("Giran", "Гиран"),
    ("Immortal Plateau", "Бессмертное плато"),
    ("Pa'agrio", "Паагрио"),
    ("Shilen", "Шилен"),
    ("Einhasad", "Эйнхасад"),
    ("Say you will help", "Сказать, что поможете"),
]


def bypass_actions(html: str) -> list[str]:
    return _ACTION_RE.findall(html)


def placeholders(html: str) -> list[str]:
    return _PLACEHOLDER_RE.findall(html)


def polish_glossary(text: str) -> str:
    for en, ru in GLOSSARY_ORDERED:
        text = text.replace(en, ru)
    return text


def _mt_chunk(raw: str) -> str:
    engines = ("alibaba", "sogou", "baidu", "yandex", "modernMt")
    last_err: Exception | None = None
    for engine in engines:
        for attempt in range(3):
            try:
                return polish_glossary(
                    ts.translate_text(raw, translator=engine, from_language="en", to_language="ru")
                )
            except Exception as err:
                last_err = err
                time.sleep(1.5 * (attempt + 1))
    raise RuntimeError(f"translate failed for {raw[:80]!r}") from last_err


def mt_plain(text: str, cache: dict[str, str]) -> str:
    raw = text.strip()
    if not raw:
        return text
    if raw in cache:
        ru = cache[raw]
    else:
        if len(raw) > 1800:
            mid = len(raw) // 2
            split = raw.rfind(" ", 0, mid)
            if split < 200:
                split = mid
            ru = _mt_chunk(raw[:split].strip()) + " " + _mt_chunk(raw[split:].strip())
        else:
            ru = _mt_chunk(raw)
        cache[raw] = ru
        time.sleep(0.5)
    if text.lstrip() == raw and text.rstrip() == raw:
        return ru
    return text.replace(raw, ru)


def translate_html(en: str, cache: dict[str, str]) -> str:
    parts = TOKEN_RE.findall(en)
    return "".join(tok if tok.startswith("<") or not tok.strip() else mt_plain(tok, cache) for tok in parts)


SKIP_IF_EXISTS = True


def emit_fragment(folder: str, bodies: dict[str, str], out_dir: Path) -> None:
    lines = ["# noqa: D100"]
    for name in sorted(bodies):
        body = bodies[name]
        esc = body.replace('"""', '\\"\\"\\"')
        lines.append(f"p(\n    {folder!r},\n    {name!r},\n    \"\"\"{esc}\"\"\",\n)")
    (out_dir / f"{folder}.py").write_text("\n".join(lines) + "\n", encoding="utf-8")


def main() -> int:
    root = Path(__file__).resolve().parents[1]
    en_root = root / "data/quests"
    out_dir = Path(__file__).resolve().parent / "_starter_village_ru_fragments"
    cache_path = out_dir / "_translate_cache.json"
    cache: dict[str, str] = {}
    if cache_path.is_file():
        cache = json.loads(cache_path.read_text(encoding="utf-8"))
    failures: list[str] = []

    for folder in QUEST_FOLDERS:
        frag_path = out_dir / f"{folder}.py"
        if SKIP_IF_EXISTS and frag_path.is_file():
            print(f"skip {folder}", flush=True)
            continue
        bodies: dict[str, str] = {}
        for en_path in sorted((en_root / folder).glob("*.htm")):
            en_body = en_path.read_text(encoding="utf-8")
            ru_body = translate_html(en_body, cache)
            if bypass_actions(en_body) != bypass_actions(ru_body):
                failures.append(f"bypass {folder}/{en_path.name}")
            if placeholders(en_body) != placeholders(ru_body):
                failures.append(f"placeholder {folder}/{en_path.name}")
            bodies[en_path.name] = ru_body
            if len(cache) % 25 == 0:
                cache_path.write_text(json.dumps(cache, ensure_ascii=False, indent=0), encoding="utf-8")
        emit_fragment(folder, bodies, out_dir)
        cache_path.write_text(json.dumps(cache, ensure_ascii=False, indent=0), encoding="utf-8")
        print(f"wrote {folder} ({len(bodies)} pages)", flush=True)

    if failures:
        for f in failures:
            print("FAIL", f)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())