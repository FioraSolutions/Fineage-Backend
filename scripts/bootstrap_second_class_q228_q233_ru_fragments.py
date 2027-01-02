#!/usr/bin/env python3
"""One-off helper: build _second_class_q228_q233_ru_fragments/*.py from L2J RU quest HTML.

Run once when adding or refreshing Q228–Q233 Russian translations. Committed fragment files
are the source of truth for CI; this script is not invoked in the PR test gate.
"""
from __future__ import annotations

import re
import sys
import urllib.error
import urllib.request
from pathlib import Path

QUEST_FOLDERS = [
    "00228_test_of_magus",
    "00229_test_of_witchcraft",
    "00230_test_of_the_summoner",
    "00231_test_of_the_maestro",
    "00232_test_of_the_lord",
    "00233_test_of_the_war_spirit",
]

L2J_RU_FOLDER = {
    "00228_test_of_magus": "_228_TestOfMagus",
    "00229_test_of_witchcraft": "_229_TestOfWitchcraft",
    "00230_test_of_the_summoner": "_230_TestOfSummoner",
    "00231_test_of_the_maestro": "_231_TestOfTheMaestro",
    "00232_test_of_the_lord": "_232_TestOfLord",
    "00233_test_of_the_war_spirit": "_233_TestOfWarspirit",
}

L2J_RU_BASE = (
    "http://svn.code.sf.net/p/l2jopensource/projects/H5/L2_Scripts_com/"
    "L2_Scripts_Revision_20720_2268/dist/gameserver/data/html/ru/quests"
)

ACTION_RE = re.compile(r'<a\s+action="([^"]*)"([^>]*)>([^<]*)</a>', re.IGNORECASE)
# Parenthetical English glosses: (Parina), (singin flowers), (Bard Rukal)
EN_GLOSS_RE = re.compile(r"\s*\([A-Za-z][^)]*\)")
CYR_FIXES = {
    "Пaрина": "Парина",
    "поющим цветам (singin flowers)": "поющим цветам",
}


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
    for old, new in CYR_FIXES.items():
        body = body.replace(old, new)
    body = EN_GLOSS_RE.sub("", body)
    body = re.sub(r"[ \t]+\n", "\n", body)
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
    """Match Fineage shipped style: single-line body when EN is single-line."""
    inner = re.sub(r"^<html><body>\s*", "", ru_merged, flags=re.IGNORECASE)
    inner = re.sub(r"\s*</body></html>\s*$", "", inner, flags=re.IGNORECASE)
    inner = inner.strip()
    inner = re.sub(r">\s+<", "><", inner)
    inner = re.sub(r"<br>\s*", "<br>\n", inner)
    inner = inner.strip()
    return f"<html><body>{inner}</body></html>"


def adapt_one(en_html: str, l2j_ru: str | None, *, manual_ru: str | None = None) -> str:
    source = manual_ru if manual_ru is not None else l2j_ru
    if source is None:
        raise ValueError("no Russian source")
    polished = polish_ru_body(source)
    merged = merge_actions_and_links(en_html, polished)
    return compact_body_html(merged)


MANUAL_RU: dict[str, str] = {
    "00232_test_of_the_lord/30565-11.htm": """<html><body>Паагрио Лорд Какай:<br>
Бессмертное пламя! Огонь, дарованный нам в начале мира Паагрио! Искра, что освещает наш храм и город днём и ночью! Каждый год шаман, проходящий Испытание Владыки, получает его от предков и возвращается, чтобы зажечь новый огонь на факелах храма и города! Теперь ты заслужил право получить знак владыки!<br>
Я горжусь тобой, потомок доблестного орочьего рода! Да примешь ты волю предков и станешь великим правителем, ведущим могучих орков к почётному будущему! Испытание пройдено! Прими знак владыки! Теджакар Орока!
</body></html>""",
    "00232_test_of_the_lord/30649-03.htm": """<html><body>
Предок Мартанкус:<br>
Первый орк, рождённый из пламени Паагрио, был могучим существом.<br>
Боги ветра, земли и воды завидовали его силе и стремились убить его.<br>
В конце концов им это удалось, но ещё до последнего вздоха могучий орк создал праотцев семи племён.<br>
Я был среди них — прародитель племени Хестуи...<br>
Прародители семи племён следовали учению Первого орка и упорно трудились, чтобы их племена процветали. Когда 108 орочьих племён укоренились на этой земле, мы поняли, что наше предназначение исполнено. Мы пришли в эту пещеру, оставив измученные тела и сохранив лишь души, чтобы наблюдать за потомками и испытывать юных шаманов, желающих стать Владыкой орков.<br>
<a action="bypass -h npc_%objectId%_QuestEvent 232 30649-04.htm">Расспросить об Испытании Владыки.</a>
</body></html>""",
}


def build_fragment_module(folder: str, entries: list[tuple[str, str]]) -> str:
    quest_num = folder.split("_", 1)[0]
    lines = ["# ruff: noqa: E501", ""]
    for name, body in sorted(entries, key=lambda x: x[0]):
        esc = body.replace("\\", "\\\\").replace('"""', '\\"\\"\\"')
        lines.append(f'p("{folder}", "{name}", """{esc}""")')
        lines.append("")
    return "\n".join(lines)


def main() -> int:
    root = repo_root()
    en_root = root / "data/quests"
    out_dir = Path(__file__).resolve().parent / "_second_class_q228_q233_ru_fragments"
    out_dir.mkdir(parents=True, exist_ok=True)
    failures: list[str] = []

    by_module: dict[str, list[tuple[str, str]]] = {f.split("_", 1)[0]: [] for f in QUEST_FOLDERS}

    for folder in QUEST_FOLDERS:
        l2j = L2J_RU_FOLDER[folder]
        en_dir = en_root / folder
        for en_path in sorted(en_dir.glob("*.htm")):
            rel = f"{folder}/{en_path.name}"
            en_html = en_path.read_text(encoding="utf-8")
            manual = MANUAL_RU.get(rel)
            l2j_ru = None if manual else fetch_l2j_ru(l2j, en_path.name)
            try:
                ru_body = adapt_one(en_html, l2j_ru, manual_ru=manual)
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