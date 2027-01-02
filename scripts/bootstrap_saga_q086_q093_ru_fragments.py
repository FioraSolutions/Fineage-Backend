#!/usr/bin/env python3
"""One-off helper: build _saga_q086_q093_ru_fragments/*.py from L2J RU quest HTML.

Run once when adding or refreshing Q086–Q093 Russian saga translations. Committed fragment files
are the source of truth for CI; this script is not invoked in the PR test gate.
"""
from __future__ import annotations

import re
import sys
import urllib.error
import urllib.request
from pathlib import Path

QUEST_FOLDERS = [
    "00086_saga_of_the_hierophant",
    "00087_saga_of_evas_saint",
    "00088_saga_of_the_archmage",
    "00089_saga_of_the_mystic_muse",
    "00090_saga_of_the_storm_screamer",
    "00091_saga_of_the_arcana_lord",
    "00092_saga_of_the_elemental_master",
    "00093_saga_of_the_spectral_master",
]

L2J_RU_FOLDER = {
    "00086_saga_of_the_hierophant": "_086_SagaOfTheHierophant",
    "00087_saga_of_evas_saint": "_087_SagaOfEvasSaint",
    "00088_saga_of_the_archmage": "_088_SagaOfTheArchmage",
    "00089_saga_of_the_mystic_muse": "_089_SagaOfTheMysticMuse",
    "00090_saga_of_the_storm_screamer": "_090_SagaOfTheStormScreamer",
    "00091_saga_of_the_arcana_lord": "_091_SagaOfTheArcanaLord",
    "00092_saga_of_the_elemental_master": "_092_SagaOfTheElementalMaster",
    "00093_saga_of_the_spectral_master": "_093_SagaOfTheSpectralMaster",
}

L2J_RU_BASE = (
    "http://svn.code.sf.net/p/l2jopensource/projects/H5/L2_Scripts_com/"
    "L2_Scripts_Revision_20720_2268/dist/gameserver/data/html/ru/quests"
)

ACTION_RE = re.compile(r'<a\s+action="([^"]*)"([^>]*)>([^<]*)</a>', re.IGNORECASE)
EN_GLOSS_RE = re.compile(r"\s*\([A-Za-z][^)]*\)")

# Align with shipped Q070–Q077 saga RU terminology (Interlude client style).
TERM_FIXES: list[tuple[str, str]] = [
    ("Tablet of Vision", "Скрижаль Видений"),
    ("tablet of vision", "Скрижаль Видений"),
    ("Stone of Commune", "Камень Общения"),
    ("stone of commune", "Камень Общения"),
    ("Goddard Castle Town", "Замковый Город Годдард"),
    ("Goddard", "Годдард"),
    ("Aden Castle Town", "Аден Замковый Город"),
    ("Aden", "Аден"),
    ("Gludio", "Глудио"),
    ("Dion", "Дион"),
    ("Rune Territory", "Руна Территории"),
    ("Valley of Saints", "Долина Святых"),
    ("Hot Springs", "Горячие Источники"),
    ("Wall of Argos", "Стена Аргоса"),
    ("Imperial Tomb", "Императорская Гробница"),
    ("Shrine of the Loyal", "Святилище Верных"),
    ("Four Sepulchers", "Четыре Склепа"),
    ("Ketra Orcs", "Орки Кетра"),
    ("Varka Silenos", "Фавны Варка"),
    ("Divine Stone of Wisdom", "Божественный Камень Мудрости"),
    ("Archon Halisha", "Архонт Халиша"),
    ("Forest of the Dead", "Лес Мёртвых"),
    ("Tower of Insolence", "Башня Дерзости"),
    ("High Priest Hollint", "Первосвященник Холлинт"),
    ("Hollint", "Холлинт"),
]


def repo_root() -> Path:
    return Path(__file__).resolve().parents[1]


def fetch_l2j_ru(l2j_folder: str, filename: str) -> str | None:
    url = f"{L2J_RU_BASE}/{l2j_folder}/{filename}"
    try:
        with urllib.request.urlopen(url, timeout=30) as resp:
            return resp.read().decode("utf-8")
    except (urllib.error.URLError, TimeoutError):
        return None


def en_actions(en_html: str) -> list[str]:
    return [m.group(1) for m in ACTION_RE.finditer(en_html)]


def polish_ru_body(ru_html: str) -> str:
    body = ru_html
    body = body.replace("<br1>", "<br>")
    body = body.replace("<BR1>", "<br>")
    for old, new in TERM_FIXES:
        body = body.replace(old, new)
    body = EN_GLOSS_RE.sub("", body)
    body = re.sub(r"[ \t]+\n", "\n", body)
    body = re.sub(r"\n{3,}", "\n\n", body)
    body = re.sub(r" +", " ", body)
    body = body.replace(" ,", ",").replace(" .", ".")
    body = body.replace("–", "-")
    return body.strip()


def merge_actions_and_links(en_html: str, ru_html: str) -> str:
    actions = en_actions(en_html)
    idx = 0

    def repl(m: re.Match[str]) -> str:
        nonlocal idx
        if idx >= len(actions):
            raise ValueError("more <a> tags in RU than actions in EN")
        action = actions[idx]
        link_text = m.group(3).strip()
        idx += 1
        extra = m.group(2) or ""
        return f'<a action="{action}"{extra}>{link_text}</a>'

    merged = ACTION_RE.sub(repl, ru_html)
    if idx != len(actions):
        raise ValueError(f"action count mismatch: en={len(actions)} ru_links={idx}")
    return merged


def compact_body_html(ru_merged: str) -> str:
    inner = re.sub(r"^<html>\s*<body>\s*", "", ru_merged, flags=re.IGNORECASE)
    inner = re.sub(r"\s*</body>\s*</html>\s*$", "", inner, flags=re.IGNORECASE)
    inner = inner.strip()
    inner = re.sub(r">\s+<", "><", inner)
    inner = re.sub(r"<br>\s*", "<br>\n", inner)
    inner = inner.strip()
    return f"<html><body>{inner}</body></html>"


def adapt_one(en_html: str, l2j_ru: str | None) -> str:
    if l2j_ru is None:
        raise ValueError("no Russian source")
    polished = polish_ru_body(l2j_ru)
    merged = merge_actions_and_links(en_html, polished)
    return compact_body_html(merged)


def build_fragment_module(folder: str, entries: list[tuple[str, str]]) -> str:
    lines = ["# ruff: noqa: E501", f"# Saga {folder.split('_', 1)[0]} Russian HTML bodies.", ""]
    for name, body in sorted(entries, key=lambda x: x[0]):
        esc = body.replace("\\", "\\\\").replace('"""', '\\"\\"\\"')
        lines.append(f'p("{folder}", "{name}", """{esc}""")')
        lines.append("")
    return "\n".join(lines)


def main() -> int:
    root = repo_root()
    en_root = root / "data/quests"
    out_dir = Path(__file__).resolve().parent / "_saga_q086_q093_ru_fragments"
    out_dir.mkdir(parents=True, exist_ok=True)
    failures: list[str] = []

    by_module: dict[str, list[tuple[str, str]]] = {f.split("_", 1)[0]: [] for f in QUEST_FOLDERS}

    for folder in QUEST_FOLDERS:
        l2j = L2J_RU_FOLDER[folder]
        en_dir = en_root / folder
        for en_path in sorted(en_dir.glob("*.htm")):
            rel = f"{folder}/{en_path.name}"
            en_html = en_path.read_text(encoding="utf-8")
            l2j_ru = fetch_l2j_ru(l2j, en_path.name)
            try:
                ru_body = adapt_one(en_html, l2j_ru)
            except Exception as exc:  # noqa: BLE001
                failures.append(f"{rel}: {exc}")
                continue
            mod = folder.split("_", 1)[0]
            by_module[mod].append((en_path.name, ru_body))

    for mod, entries in by_module.items():
        folder = next(f for f in QUEST_FOLDERS if f.startswith(mod + "_"))
        text = build_fragment_module(folder, entries)
        (out_dir / f"{mod}.py").write_text(text, encoding="utf-8")
        print(f"Wrote {out_dir / f'{mod}.py'} ({len(entries)} pages)")

    if failures:
        for line in failures:
            print(line, file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())