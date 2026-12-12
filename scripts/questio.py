#!/usr/bin/env python3
"""Shared I/O for Fineage quest pack: data/quests/_meta.json + data/quests/<id>_<slug>/quest.json (+ HTML siblings)."""
from __future__ import annotations

import json
import os
import pathlib
import re
import shutil

ROOT = pathlib.Path(__file__).resolve().parent.parent
QUESTS_DIR = ROOT / "data" / "quests"
META_PATH = QUESTS_DIR / "_meta.json"

MOBIUS_CT0_CACHE = ROOT / ".cache/l2j-mobius/L2J_Mobius_CT_0_Interlude"
VENDORED_MOBIUS_QUEST_DIALOGS = ROOT / "data/mobius-quest-dialogs/scripts/quests"
# The pinned CT0 checkout always wins. The vendored copy is only a CI fallback for runners with no ``ref/``
# checkout, and it is checked for the CT0 dialog dialect before any page is served from it (see
# :func:`_require_ct0_dialect`): a page from a later chronicle spells its links ``bypass Script`` instead of
# ``bypass -h Quest``, and serving one would silently port another chronicle's text and events.
MOBIUS_QUEST_ROOT_CANDIDATES = (
    MOBIUS_CT0_CACHE / "dist/game/data/scripts/quests",
    ROOT / "ref/mobius-ct0-interlude/dist/game/data/scripts/quests",
    ROOT / "ref/mobius-ct0-interlude/data/scripts/quests",
    VENDORED_MOBIUS_QUEST_DIALOGS,
)
CT0_LINK = re.compile(r"bypass -h Quest\b")
LATER_CHRONICLE_LINK = re.compile(r"bypass Script\b")


def mobius_quest_source_root() -> pathlib.Path:
    """Live Mobius CT0 tree (cache) used by scripts/import_mobius_quest_html.py."""
    dist = MOBIUS_CT0_CACHE / "dist/game/data/scripts/quests"
    if dist.is_dir():
        return dist
    ref = ROOT / "ref/mobius-ct0-interlude/dist/game/data/scripts/quests"
    if ref.is_dir():
        return ref
    raise SystemExit(
        "Mobius CT0 quest scripts not found under .cache/l2j-mobius/L2J_Mobius_CT_0_Interlude "
        "or ref/mobius-ct0-interlude — cannot import quest HTML."
    )


def _mobius_html_candidates(src: pathlib.Path, name: str) -> list[pathlib.Path]:
    """The files a Mobius dialog reference can mean: the literal name, then both extensions for its stem.

    Mobius stores some pages as ``.htm`` and some as ``.html``, and a script may name either ("30583-05.htm" for a
    file stored as ``30583-05.html``). The port has to follow the script's intent, not the extension it happened to
    type, so both are tried for the same stem.
    """
    stem = os.path.splitext(name)[0]
    out = [src / name]
    for ext in (".htm", ".html"):
        candidate = src / f"{stem}{ext}"
        if candidate not in out:
            out.append(candidate)
    bare = src / stem
    if bare not in out:
        out.append(bare)
    return out


def _require_ct0_dialect(path: pathlib.Path, text: str) -> str:
    """Refuse a dialog page that belongs to a later chronicle.

    CT0 pages link with ``bypass -h Quest <script> <page>``. A later chronicle spells the same link
    ``bypass Script <script> <page>``; porting such a page would carry another chronicle's text, events and rewards
    into the CT0 quest. There is no correct automatic rewrite, so the page is rejected by name instead.
    """
    if LATER_CHRONICLE_LINK.search(text) and not CT0_LINK.search(text):
        raise SystemExit(
            f"{path} is not a CT0 Interlude dialog page: it uses the later-chronicle "
            f"`bypass Script` link instead of `bypass -h Quest`. Re-import the pinned CT0 tree "
            f"(python3 scripts/import_mobius_quest_html.py) or fix the vendored snapshot."
        )
    return text


def mobius_quest_html(qroot: pathlib.Path, script: str, qid: int, name: str) -> str:
    """Load one Mobius quest dialog and rewrite Quest bypass links for Fineage.

    The pinned Mobius tree is searched first; the vendored copy is a CI fallback for runners without ``ref/``, and
    every page read from it must pass the CT0 dialect check. A page the pinned tree does not have is an error: no
    other chronicle may stand in for it.
    """
    roots = [qroot] + [root for root in MOBIUS_QUEST_ROOT_CANDIDATES if root != qroot]
    for root in roots:
        src = root / script
        for path in _mobius_html_candidates(src, name):
            if path.is_file():
                text = _require_ct0_dialect(path, path.read_text(encoding="utf-8").strip())
                return re.sub(
                    rf"bypass -h Quest {re.escape(script)} ([A-Za-z0-9_\-]+)(?:\.html?)?",
                    lambda m: f"quest_event:{qid}:{m.group(1)}",
                    text,
                )
    raise SystemExit(f"{script}: missing html {name}")


SCRIPT_EVENT_LINK = r"bypass -h Script {script} ([A-Za-z0-9_\-]+)"
SCRIPT_QUEST_LINK = re.compile(r'action="bypass Script"')

# ---- tracked dialog pages ---------------------------------------------------------------------------------------
# Some packs ship their Mobius pages byte for byte (Q255 / Q999 tutorial pages). The one source of those bytes is
# the snapshot tracked in this repository. A local ``ref/`` checkout is a second copy of the same files and it does
# differ (issue #1211: 46 Q255 pages carry other wording, link spellings and image heights), so a page that ships
# must never be read from it: every accessor below refuses any root but the tracked snapshot and names both paths.
HTML_ACTION = re.compile(r'action="([^"]*)"')
TUTORIAL_LINK = re.compile(r'action="link ([A-Za-z0-9_\-]+)"')


def tracked_quest_pages(script: str) -> pathlib.Path:
    """The one tracked folder a shipping Mobius page may come from."""
    root = VENDORED_MOBIUS_QUEST_DIALOGS / script
    if not root.is_dir():
        raise SystemExit(
            f"{script}: tracked Mobius dialog folder {root.relative_to(ROOT)} is missing. Restore it from git — "
            f"a page that ships in data/quests is never read from ref/."
        )
    return root


def tracked_page(script: str, name: str) -> pathlib.Path:
    """One tracked Mobius page by the name its script uses; a name the snapshot lacks is an error with the path."""
    folder = tracked_quest_pages(script)
    for path in _mobius_html_candidates(folder, name):
        if path.is_file():
            return path
    raise SystemExit(
        f"{script}: missing page {name}; expected it at {(folder / name).relative_to(ROOT)} "
        f"(tracked Mobius snapshot — ref/ is never a source for a page that ships)."
    )


def canonical_tutorial_links(path: pathlib.Path, text: str) -> str:
    """Fold a Q255 tutorial page's ``link <EVENT>`` anchors into the event the tutorial window actually sends.

    Mobius writes its tutorial anchors ``action="link TE023"``: the retail client strips the ``link`` verb and sends
    ``TE023`` in ``RequestTutorialLinkHtml``, which ``Q00255_Tutorial.onEvent`` reads as ``TE`` + ``parseInt`` of the
    tail. Fineage's page renderer forwards the action verbatim, so without this fold the server would receive the
    string ``link TE023``, which no branch of the script handles. The verb is therefore folded here, once, at
    generation — the same way ``mobius_script_html`` folds the ``bypass -h Quest``/``bypass -h Script`` spellings of
    a ``Script`` page. Any other action spelling is a link this pack has never seen, so it throws with the file.
    """
    text = TUTORIAL_LINK.sub(r'action="\1"', text)
    stray = [a for a in HTML_ACTION.findall(text) if not re.fullmatch(r"[A-Za-z0-9_\-]+", a)]
    if stray:
        raise SystemExit(f"{path}: unknown tutorial action spelling {stray}")
    return text


def canonical_script_links(path: pathlib.Path, text: str, script: str) -> str:
    """Fold a CT0 ``Script`` page's handler spelling into the one form the loader reads.

    A Mobius ``Script`` (``Q00999_T0Tutorial``) links its own events ``bypass -h Script <script> <event>``, but the
    datapack writes some of them ``bypass -h Quest <script> <event>`` (the same handler under its old name). The
    loader only accepts the ``Script`` spelling, so that one shape is folded here, once, before the page is
    converted. The bare ``bypass Script`` quest-list button is the loader's own shape and is left alone; any other
    ``bypass`` is a spelling this pack has never seen and throws with the file and the leftover links.
    """
    self_event = rf'action="bypass -h Quest {re.escape(script)} ([A-Za-z0-9_\-]+)"'
    text = re.sub(self_event, rf'action="bypass -h Script {script} \1"', text)
    stray = [link for link in re.findall(r'action="bypass[^"]*"', text)
             if link not in ('action="bypass Script"', 'action="bypass -h npc_%objectId%_Quest"')
             and f"Script {script} " not in link]
    if stray:
        raise SystemExit(f"{path}: unknown Script bypass spelling {stray}")
    return text


def mobius_script_html(script: str, qid: int, name: str) -> str:
    """Load one dialog page of a Mobius CT0 ``Script`` (not a ``Quest``) and rewrite its links for Fineage.

    CT0 scripts such as ``Q00999_T0Tutorial`` link their own events with ``bypass -h Script <script> <event>`` and
    the NPC quest list with ``bypass Script``; that is the CT0 Script dialect, not a later chronicle. Script events
    become ``quest_event:<qid>:<event>`` and the bare quest link becomes the NPC's ``Quest`` bypass. Any other
    ``bypass`` left on the page is an error naming the file.
    """
    for root in MOBIUS_QUEST_ROOT_CANDIDATES:
        src = root / script
        for path in _mobius_html_candidates(src, name):
            if not path.is_file():
                continue
            text = path.read_text(encoding="utf-8").strip()
            text = re.sub(SCRIPT_EVENT_LINK.format(script=re.escape(script)),
                          lambda m: f"quest_event:{qid}:{m.group(1)}", text)
            text = SCRIPT_QUEST_LINK.sub('action="bypass -h npc_%objectId%_Quest"', text)
            stray = re.findall(r'action="bypass(?! -h npc_%objectId%_Quest")[^"]*"', text)
            if stray:
                raise SystemExit(f"{path}: unported Script links {stray}")
            return text
    raise SystemExit(f"{script}: missing html {name}")


def mobius_quest_root() -> pathlib.Path:
    """Root of Mobius quest script folders (for generator html_loader)."""
    for path in MOBIUS_QUEST_ROOT_CANDIDATES:
        if path.is_dir():
            return path
    raise SystemExit(
        "Quest dialog source missing. Run: python3 scripts/import_mobius_quest_html.py "
        "(requires Mobius CT0 under .cache/l2j-mobius/L2J_Mobius_CT_0_Interlude)."
    )


def mobius_quest_java(script: str) -> pathlib.Path:
    """The pinned Mobius ``<script>.java``, resolved from the live cache or the vendored reference tree."""
    for root in MOBIUS_QUEST_ROOT_CANDIDATES:
        path = root / script / f"{script}.java"
        if path.is_file():
            return path
    raise FileNotFoundError(
        f"Mobius quest script {script}.java is missing from every known Mobius tree: "
        + ", ".join(str(p) for p in MOBIUS_QUEST_ROOT_CANDIDATES))


def mobius_case_span(text: str, label: str) -> tuple[int, int] | None:
    """Character span of one ``case "<label>":`` block (up to the next ``case``/``default`` label).

    Mobius puts a page's whole effect inside its own ``case`` block of ``onAdvEvent``. Reading rewards from that
    span keeps a branch's numbers attached to the branch: a script that pays 450 on one page and 1850 on another is
    two different answers, and a generator that merged them would invent a third.
    """
    labels = [(m.start(), m.group(1)) for m in re.finditer(r'case\s+"([^"]+)"\s*:', text)]
    for index, (start, name) in enumerate(labels):
        if name != label:
            continue
        end = labels[index + 1][0] if index + 1 < len(labels) else len(text)
        default = text.find("default:", start, end)
        return start, (default if default != -1 else end)
    return None


def mobius_quest_rewards(script: str, event: str | None = None) -> list[dict]:
    """Every ``giveAdena`` / ``addExpAndSp`` / ``rewardItems`` call of one Mobius quest script, in source order.

    A quest generator must not type reward numbers by hand: it asks the pinned Mobius script for them. Each entry
    keeps the Java line number so a divergence report can point at the original. Items resolve through the script's
    own ``private static final int NAME = value;`` and ``ItemHolder(NAME, id)`` constants. With ``event`` the
    answer is only the reward calls inside that page's case block; a page the script never handles raises instead
    of returning an empty list.
    """
    text = mobius_quest_java(script).read_text(encoding="utf-8", errors="replace")
    span = None
    if event is not None:
        span = mobius_case_span(text, event)
        if span is None:
            raise ValueError(f"Mobius script {script} has no case block for page {event!r}")
    consts: dict[str, int] = {}
    for m in re.finditer(r"(?:static\s+final\s+)?(?:int|ItemHolder)\s+([A-Z0-9_]+)\s*=\s*"
                         r"(?:new\s+ItemHolder\(\s*|)(\d+)", text):
        consts[m.group(1)] = int(m.group(2))
    out: list[dict] = []
    for m in re.finditer(r"(giveAdena|addExpAndSp|rewardItems)\s*\(([^;]*)\)\s*;", text):
        if span is not None and not (span[0] <= m.start() < span[1]):
            continue
        kind, args = m.group(1), m.group(2)
        line = text.count("\n", 0, m.start()) + 1
        parts = [p.strip() for p in re.split(r",(?![^()]*\))", args)]
        if kind == "giveAdena":
            out.append({"kind": "adena", "amount": _mobius_int(parts[1], consts), "line": line})
        elif kind == "addExpAndSp":
            out.append({"kind": "exp_sp", "exp": _mobius_int(parts[1], consts),
                        "sp": _mobius_int(parts[2], consts), "line": line})
        else:
            out.append({"kind": "item", "itemId": _mobius_int(parts[1], consts),
                        "count": _mobius_int(parts[2], consts), "line": line})
    return out


def _mobius_int(token: str, consts: dict[str, int]) -> int:
    token = token.strip()
    if token in consts:
        return consts[token]
    m = re.fullmatch(r"-?\d+(?:\s*\*\s*\d+|)", token)
    if not m:
        raise ValueError(f"reward argument {token!r} is not a literal or a script constant")
    return int(eval(token, {"__builtins__": {}}, {}))  # noqa: S307 - digits and '*' only (regex above)


def slugify(name: str) -> str:
    s = re.sub(r"[^a-z0-9]+", "_", (name or "quest").lower()).strip("_")
    return (s[:48] or "quest")


def quest_dir(quest_id: int, name: str) -> pathlib.Path:
    return QUESTS_DIR / f"{int(quest_id):05d}_{slugify(name)}"


def ensure_meta(reference: str | None = None, max_active: int = 25, talk_range: int = 150) -> None:
    QUESTS_DIR.mkdir(parents=True, exist_ok=True)
    meta = {"maxActive": max_active, "talkRange": talk_range}
    if META_PATH.exists():
        old = json.loads(META_PATH.read_text(encoding="utf-8"))
        if "maxActive" in old:
            meta["maxActive"] = old["maxActive"]
        if "talkRange" in old:
            meta["talkRange"] = old["talkRange"]
        if reference:
            meta["reference"] = reference
        elif "reference" in old:
            meta["reference"] = old["reference"]
    elif reference:
        meta["reference"] = reference
    META_PATH.write_text(json.dumps(meta, indent=2, ensure_ascii=False) + "\n", encoding="utf-8")


def _html_filename(dialog: dict, index: int) -> str:
    parts = [str(dialog.get("npcId", 0)), str(dialog.get("hook", "talk"))]
    if dialog.get("event"):
        parts.append(str(dialog["event"]))
    if dialog.get("cond") is not None:
        parts.append(f"c{dialog['cond']}")
    parts.append(f"{index:03d}")
    return "-".join(parts) + ".htm"


def externalize_html(quest: dict, folder: pathlib.Path) -> dict:
    """Copy quest dict; write non-empty HTML to sibling files and replace with htmlFile."""
    out = dict(quest)
    dialogs = []
    for i, raw in enumerate(quest.get("dialogs") or []):
        d = dict(raw)
        html = d.get("html")
        if html is None:
            dialogs.append(d)
            continue
        text = html if isinstance(html, str) else str(html)
        if text.strip() == "":
            d["html"] = ""
            d.pop("htmlFile", None)
            dialogs.append(d)
            continue
        name = _html_filename(d, i)
        (folder / name).write_text(text, encoding="utf-8")
        d.pop("html", None)
        d["htmlFile"] = name
        dialogs.append(d)
    out["dialogs"] = dialogs
    return out


def find_quest_dir(quest_id: int) -> pathlib.Path | None:
    prefix = f"{int(quest_id):05d}_"
    if not QUESTS_DIR.is_dir():
        return None
    for p in QUESTS_DIR.iterdir():
        if p.is_dir() and p.name.startswith(prefix):
            return p
    return None


def normalize_dialogs(quest: dict) -> None:
    """Reject the two ``when`` values an ``event`` row can never match, in place.

    Mobius ``onAdvEvent`` begins with ``getQuestState(player, false)`` and returns when the row is missing, so the
    state an event row runs in is whatever its ``case`` block already requires: a page that starts the quest or is
    reached from a greeting runs with the row still ``CREATED`` in Mobius, which this engine models as "no row"
    (``absent``), while a page that only exists at ``isCond(n)`` runs in ``STARTED``. The generator that knows the
    branch writes that value; what must not survive is ``any`` (matches a player who never spoke to the NPC) and
    ``completed`` (Mobius answers ``getAlreadyCompletedMsg`` and no ``case`` runs) on an ``event`` row.
    """
    for row in quest.get("dialogs") or []:
        if row.get("hook") != "event":
            continue
        if row.get("when") in (None, "", "any", "completed"):
            row["when"] = "absent"


def upsert_quest(quest: dict) -> pathlib.Path:
    """Write one quest pack folder (replace existing id folder). Returns folder path."""
    qid = int(quest["id"])
    name = quest["name"]
    ensure_meta()
    normalize_dialogs(quest)
    for old in list(QUESTS_DIR.iterdir()) if QUESTS_DIR.is_dir() else []:
        if old.is_dir() and old.name.startswith(f"{qid:05d}_"):
            shutil.rmtree(old)
    folder = quest_dir(qid, name)
    folder.mkdir(parents=True, exist_ok=True)
    body = externalize_html(quest, folder)
    (folder / "quest.json").write_text(
        json.dumps(body, indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
    )
    return folder


def upsert_quests(quests: list[dict]) -> None:
    for q in quests:
        upsert_quest(q)


def iter_quest_json() -> list[pathlib.Path]:
    if not QUESTS_DIR.is_dir():
        return []
    return sorted(QUESTS_DIR.glob("*/quest.json"))


def load_all_quests() -> list[dict]:
    rows = []
    for path in iter_quest_json():
        rows.append(json.loads(path.read_text(encoding="utf-8")))
    rows.sort(key=lambda q: q["id"])
    return rows
