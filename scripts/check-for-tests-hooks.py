#!/usr/bin/env python3
"""Audit and guard of the test-only hooks in src/ (issue #1225).

A hook is a member of production code whose name says it exists for tests: ``*ForTest`` or ``*ForTests``
(methods, properties, fields, constructors). They are not a category of their own — they are the visible end of
a missing seam (no clock, no random source, no persistence port) or of a test reaching into world internals.

``--check`` compares the hooks found on disk with the frozen baseline and fails when a hook is added. The number
may only go down: a PR that removes a hook rewrites the baseline in the same commit, and nothing may re-introduce
one without this check going red and the reviewer seeing a new line in the baseline diff.

``--write-doc`` regenerates the audit table in ``docs/audit/for-tests-hooks.md`` from the same scan, so the table
and the guard can never disagree about which hooks exist.

Hook identity = path + member name, not line number: moving a hook in a file is not a new hook. Overloads of one
name in one file count once, and the doc lists every declaration line.
"""
from __future__ import annotations

import argparse
import collections
import pathlib
import re
import sys

ROOT = pathlib.Path(__file__).resolve().parent.parent
SRC = ROOT / "src"
BASELINE = ROOT / "docs/audit/for-tests-hooks.baseline.txt"
DOC = ROOT / "docs/audit/for-tests-hooks.md"

HOOK_NAME = re.compile(r"\b([A-Za-z_][A-Za-z0-9_]*ForTests?|ForTests?)\b")
# A declaration line carries at least one modifier before the member name. A usage line (``x.FooForTest(...)``)
# has none, which is what keeps call sites out of the scan.
MODIFIERS = re.compile(
    r"^\s*(?:\[[^\]]*\]\s*)*"
    r"((?:public|internal|private|protected|static|readonly|sealed|override|virtual|const|event|new|unsafe|extern"
    r"|async|partial|volatile|required)\s+)+"
)
MEMBER_CONTINUES = ("(", "=", "{", ";", "<", "")

# ---- shunts ----------------------------------------------------------------------------------------------------
# What a hook stands in for, which is also the seam that removes it. Ordered: the first matching rule wins, so the
# narrower rules (a hook production code itself calls) sit above the name-based ones.
SHUNTS = {
    "dangerous": (
        "changes production behaviour",
        "the hook is read or invoked by production code, not only by a test",
        "move observability to the real port (log, metric, wire) and mutation to the real command path",
    ),
    "time": (
        "time",
        "the production clock or one simulation step: it substitutes «now», or runs a tick by hand",
        "`IZoneTime` already exists (`src/Fineage.Zone/Time/ZoneTime.cs`): pass the clock and `now` explicitly; for "
        "ticks expose one public `Tick` instead of per-subsystem tick hooks",
    ),
    "random": (
        "randomness",
        "a roll: crit, drop, skill success",
        "the seam already exists: `IRegionRandom` / `SeededRegionRandom` (`src/Fineage.Zone/Simulation/RegionRandom.cs`) "
        "is seeded per (world seed, purpose, region), so thread it into the rolling subsystem instead of a settable field",
    ),
    "persistence": (
        "disk / durability",
        "persistence: the snapshot worker, the durable economy commit, file writes",
        "one worker port (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId` is one interface) and a file-write port "
        "instead of static callbacks",
    ),
    "network": (
        "network observation",
        "fan-out and audience: who received a packet, what entered a frame",
        "assert on the packets the fake `NetBridge` already records, instead of reading world indexes",
    ),
    "combat": (
        "combat pipeline",
        "damage, kills, swings, casts: a test-injected shortcut into the combat pipeline",
        "drive the pipeline through its real entry (`AttackRequest`, target death, the NPC think tick); where a "
        "trace already exists (`CombatTrace`) assert on that",
    ),
    "fixture": (
        "world fixture",
        "state setup: spawn, placement, party, stats — what a player or the spawn system does in production",
        "no production seam needed: a world builder in the test project (spawn through the real enter path), then "
        "delete the hook from `src/`",
    ),
    "state": (
        "domain state",
        "reading or forcing domain internals: a collection, a state machine, a stored value (clan, hall, siege, "
        "pets, fishing, telemetry, the enter sequence)",
        "go through the real entry (packet, bypass, command) that already exists, or rewrite the assertion to "
        "observable behaviour",
    ),
}

# How each hook leaves `src/`: (a) a real public API/port exists, (b) a shared seam is needed, (c) the test checks
# internals and must move to observable behaviour. Per-shunt default, then per-hook overrides.
REMOVAL_TAG = {
    "dangerous": "a",
    "time": "a",
    "random": "b",
    "persistence": "b",
    "network": "a",
    "combat": "a",
    "fixture": "c",
    "state": "a",
}

REMOVAL = {
    # (tag, text) — only where the default tag is wrong or the text has to name the concrete API.
    "BeforeReplaceForTests": ("b", "static callback in the write path → a file-write port (`ITempFileHook` or an "
                                   "`AtomicFile` strategy) passed to the writer, not a process-wide static"),
    "BeforeDirectorySyncForTests": ("b", "same static callback in the fsync path → the same port"),
    "TryMarkOwnedForTest": ("a", "`public` mutator → the real activation path (`TryActivate` from a drop roll or the "
                                 "admin command)"),
    "ClearForTest": ("c", "`public` reset of every cursed-weapon runtime → each test builds its own manager"),
    "PathForTests": ("a", "rename to `Path`: production prints it in the audit error log"),
    "ForcePeriodForTests": ("a", "the period comes from `ISevenSignsStore`; seed a store snapshot instead"),
    "PauseForTests": ("b", "worker port `IPersistWorker.Pause`"),
    "ResumeForTests": ("b", "worker port `IPersistWorker.Resume`"),
    "HoldWorkerBeforeReadForTest": ("b", "test-only field read inside the dispatcher loop → an injected batch "
                                        "scheduler/backpressure policy"),
    "BatchDelayForTest": ("b", "test-only field read inside the dispatcher loop → the same scheduler port"),
    "WakeSignalCountForTest": ("c", "the observable is «a submission wakes the loop»: wait on the completion, do not "
                                    "count semaphore credits"),
    "PlayersForTests": ("c", "`EconomyWorldReconciler` is only called from tests — move it to the test project"),
    "LedgerForTests": ("c", "`EconomyWorldReconciler` is only called from tests — move it to the test project"),
    "RefreshKnownSkillsForTest": ("a", "rename to `RefreshKnownSkills`; the load-test provisioning already calls it"),
    "InsideZoneIdForTests": ("a", "`PlayerInsideMobiusZone` must ask the rule-zone registry; today it answers "
                                  "`false`, which is a missing feature, not a test"),
    "InSiegeZoneForTests": ("a", "rename to `InSiegeZone`; its only caller is `SkillCastConditionContext`"),
    "MeleeHitAppliedForTest": ("a", "`CombatTrace.Write(\"combat.hit\", …)` already emits every applied swing"),
    "LastDeathDropNpcIdForTest": ("a", "assert on the ground item the drop path creates, not on the last npc id"),
    "NpcSaysForTest": ("a", "the line is fanned out as `CreatureSay`; assert on the recorded packet"),
    "LastNpcHtmlForTest": ("a", "the page is fanned out as `NpcHtml`; assert on the recorded packet"),
    "LastLedgerInvariantMessageForTests": ("a", "`ZoneLog.Error` and the reconciler violation already carry it"),
    "BeforeEconomyReplyReleaseForTests": ("b", "the reservation release waits on the persist port; inject a port that "
                                              "signals when the batch is durable"),
    "SetPolicyForTest": ("b", "`static` allowlist → inject an `IAdminPolicy` (loaded from the file in production)"),
    "SetNamesForTest": ("b", "same port; this is the shorthand over `SetPolicyForTest`"),
    "SubmissionWakeCountForTest": ("c", "wraps the ingress hook; the observable is a woken submission"),
    "PauseDrainerForTest": ("b", "the metrics collector's drain loop → an injectable drainer/tick"),
    "ResetForTest": ("c", "reset the state machine by constructing a fresh one in the test"),
    "RunStepForTest": ("a", "the step exists as `StepSimulationRaw`; expose one `RunStep` and use it from `src/`"),
    "DriveForTest": ("a", "`_affinity.Drive()` is production already; expose one `Drive`"),
    "JoinPartyForTest": ("a", "party formation goes through `JoinParty`; use it"),
}

# Hooks that are production behaviour whatever their call sites say: a public mutator any assembly can call, a
# static that changes the process, a hook production writes to through a private field, or a hook whose only caller
# is a hook inside src/. The scan also marks a hook dangerous when src/ itself names it; this set covers the ones the
# scan cannot see (a private field written by production, a `public` method nobody calls yet).
DANGEROUS_PUBLIC = {
    "SetPolicyForTest", "SetNamesForTest",
    "BeforeReplaceForTests", "BeforeDirectorySyncForTests",
    "TryMarkOwnedForTest", "ClearForTest",
    "PauseForTests", "ResumeForTests",
    "ForcePeriodForTests",
    "NpcSaysForTest", "LastNpcHtmlForTest",
    "LastLedgerInvariantMessageForTests",
    "MeleeHitAppliedForTest", "LastDeathDropNpcIdForTest",
    "InsideZoneIdForTests", "InSiegeZoneForTests",
    "PathForTests",
    "RefreshKnownSkillsForTest",
}

# Hook classification overrides where the name-based rule lands wrong. Kept short and explicit: a silent
# mis-shunt would put a production hazard in a cosmetic batch.
FORCED_SHUNT = {
    "SubmissionWakeCountForTest": "network",   # reached only from another hook, never from shipping code
    "RunStepForTest": "time",                  # plumbing: it wraps one simulation step
    "DriveForTest": "time",
    "TickFishingChampionshipForTests": "time",
    "PauseDrainerForTest": "time",
    "ResetForTest": "state",
    "JoinPartyForTest": "fixture",
    "ForTest": "fixture",                      # bare factory name (`DeathRuleCatalog.ForTest`)
    "ForTests": "fixture",                     # bare factory name (`RaidBossPointsCatalog.ForTests`)
}

# Concrete "what it changes in production" for the dangerous hooks; the generic sentence is useless in a review.
NOTES = {
    "BeforeReplaceForTests": "static callback fired inside `AtomicJsonFile` **on every atomic write**; it is a global "
                            "that also serialises writers, so a test that sets it affects any other world in the process",
    "BeforeDirectorySyncForTests": "same static callback in the fsync path — a global in the durability sequence",
    "TryMarkOwnedForTest": "**public** method that activates a cursed weapon on a player with a caller-chosen owner and "
                           "expiry — no drop, no roll, no privilege check",
    "ClearForTest": "**public** method that resets every cursed weapon runtime in the process",
    "ForcePeriodForTests": "sets the Seven Signs period directly, skipping the seal cycle — any assembly can call it",
    "PauseForTests": "**public** method that stops the character-snapshot worker, i.e. stops persisting online players",
    "ResumeForTests": "**public** counterpart that restarts it",
    "HoldWorkerBeforeReadForTest": "`FanoutDispatcher` waits on this event **inside its worker loop**",
    "BatchDelayForTest": "`FanoutDispatcher` sleeps this long per batch inside its worker loop",
    "WakeSignalCountForTest": "`ZoneWorldCommands` exposes it, so the wake counter is part of the world's surface",
    "PlayersForTests": "read by `EconomyWorldReconciler`",
    "RefreshKnownSkillsForTest": "the load-test economy provisioning (`ZoneWorldLoadTestEconomy`) calls it",
    "InsideZoneIdForTests": "production answers `false` unconditionally, so `ConditionPlayerInsideZone` can never match a "
                            "rule zone; the hook's name hides that this is a missing feature",
    "InSiegeZoneForTests": "the production answer of `SkillCastConditionContext.InSiegeZone` — every siege skill check "
                           "goes through a method named for tests",
    "MeleeHitAppliedForTest": "invoked on **every melee hit applied**, so the combat path must ask the hook every swing",
    "LastDeathDropNpcIdForTest": "written by the death-drop path on every kill",
    "BeforeEconomyReplyReleaseForTests": "the economy reply path invokes it before releasing a reservation",
    "LedgerForTests": "read by `EconomyWorldReconciler`",
    "LastLedgerInvariantMessageForTests": "written whenever a ledger invariant fails",
    "NpcSaysForTest": "`NpcSay` appends **every line every NPC says** to a list production never reads — unbounded "
                      "growth for the life of the process",
    "LastNpcHtmlForTest": "`SendHtml` retains **every rendered page** (a full string per dialog) for the process lifetime",
    "SetPolicyForTest": "**static** — replaces the admin allowlist for the whole process, bypassing the file and the "
                        "environment check; a test that forgets to reset it leaves every world in the process open or "
                        "closed",
    "SetNamesForTest": "**static** shorthand over `SetPolicyForTest`, same global effect",
    "PathForTests": "the admin-audit **error** log prints it, so the audit sink's path is part of production output",
    "SubmissionWakeCountForTest": "wraps another hook (`ZoneCommandIngress.WakeSignalCountForTest`)",
    "RunStepForTest": "chained by other hooks **inside `src/`** (`ZoneWorldSpoil.Members`, `ZoneWorldNpcSkills`), so it "
                      "is production plumbing, not a leaf",
    "DriveForTest": "called by the leave path inside `src/` (`ZoneWorld.Members.Leave`)",
    "JoinPartyForTest": "one overload calls the other from `src/`",
    "PauseDrainerForTest": "pauses the telemetry drainer inside the collector",
}


# Names that are test seams without a `ForTest` in them. The ratchet cannot key on these (a docstring is not a
# name), so they are audited and listed separately, and the first batch of the plan widens the guard once they are
# named consistently.
SEAM_DOC = re.compile(
    r"(test hook|test-hook|test seam|test-only|test only|for tests|settable for tests|admin / test seam)",
    re.IGNORECASE)
DECL = re.compile(
    r"^\s*(?P<mods>(?:(?:public|internal|private|protected|static|readonly|sealed|override|virtual|const|event|new"
    r"|unsafe|extern|async|partial|volatile|required)\s+)+)"
    r"(?:[\w<>,\[\]\?\.]+\s+)?(?P<name>[A-Za-z_][A-Za-z0-9_]*)\s*(?P<rest>\(|\{|=>|;|=|<)")
# Directories whose settable properties are wire DTOs, not state: a test that fills a message is not using a seam.
DTO_PREFIXES = ("src/Fineage.Protocol/", "src/Fineage.Net.Contract/")
SETTABLE = re.compile(
    r"^\s*(?:internal|public)\s+(?!static)(?:readonly\s+)?[\w<>,\[\]\?\. ]+\s+([A-Za-z_][A-Za-z0-9_]*)\s*"
    r"\{\s*get;\s*(?:private\s+)?set;\s*\}")
# A write to the property of some object (``bench.World.Water = …``), not an object-initializer (``{ Shield = … }``):
# filling a freshly built DTO is not reaching into production state.
WRITE = re.compile(r"\.\s*([A-Za-z_][A-Za-z0-9_]*)\s*=(?!=)")
# Production also assigns its own properties without a receiver: ``Doors = SharedDoors.Value;`` in the constructor.
BARE_WRITE = re.compile(r"^\s*(?:this\.)?([A-Za-z_][A-Za-z0-9_]*)\s*=(?!=)")
# Shapes whose setters exist for a serializer or a fixture, not for a test reaching into production: a snapshot or a
# DTO is data on the way to disk or the wire.
TYPE_DECL = re.compile(r"\b(?:class|record|struct)\s+([A-Za-z_][A-Za-z0-9_]*)")
DTO_TYPE = re.compile(r"(Dto|DTO|Snapshot|State|Json|Wire|Msg|Frame|Row|Net)$")


def documented_seams() -> list[dict]:
    """Members whose own docstring calls them a test seam, kept only when the structure agrees.

    The docstring alone is too noisy (`DefaultSecret is for tests/loopback only` sits next to a production
    constructor). A documented seam is counted only when nothing in shipping code calls it — the docstring explains
    *why* a member exists, the absence of shipping callers proves it is test-only.
    """
    candidates: list[dict] = []
    for path in sorted(SRC.rglob("*.cs")):
        rel = path.relative_to(ROOT).as_posix()
        lines = path.read_text(encoding="utf-8", errors="replace").splitlines()
        for index, line in enumerate(lines):
            if "ForTest" in line or not SEAM_DOC.search(line):
                continue
            for look in range(index + 1, min(index + 6, len(lines))):
                decl = DECL.match(lines[look])
                if not decl:
                    continue
                name = decl.group("name")
                if name.endswith(("ForTest", "ForTests")):
                    break
                candidates.append({"name": name, "file": rel, "line": look + 1, "sig": lines[look].strip(),
                                   "note": line.strip().lstrip("/*- ").rstrip("*/ ")})
                break
    if not candidates:
        return []

    names = {c["name"] for c in candidates}
    src_calls: dict[str, int] = collections.defaultdict(int)
    for path in SRC.rglob("*.cs"):
        rel = path.relative_to(ROOT).as_posix()
        for number, line in enumerate(path.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
            for match in re.finditer(r"\b([A-Za-z_][A-Za-z0-9_]*)\b", line):
                if match.group(1) in names:
                    if not any(c["name"] == match.group(1) and c["file"] == rel and c["line"] == number
                               for c in candidates):
                        src_calls[match.group(1)] += 1
    test_calls: dict[str, int] = collections.defaultdict(int)
    for root in (ROOT / "tests", ROOT / "tools"):
        if not root.is_dir():
            continue
        for path in root.rglob("*.cs"):
            for match in re.finditer(r"\b([A-Za-z_][A-Za-z0-9_]*)\b",
                                     path.read_text(encoding="utf-8", errors="replace")):
                if match.group(1) in names:
                    test_calls[match.group(1)] += 1
    return [c for c in candidates if src_calls[c["name"]] == 0 and test_calls[c["name"]] > 0]


def test_only_setters() -> list[dict]:
    """Settable `internal`/`public` members of state classes that production never assigns — only tests do.

    A settable property is legitimate when production writes it (config loaded at boot). It is a seam when the only
    writer is a test, because then the property exists to let a test reach in. Excluded, because their setters exist
    for a serializer and not for tests: wire DTOs, snapshot/DTO shapes, and object-initializer literals.
    """
    declared: dict[str, dict] = {}
    src_writes: dict[str, set[str]] = collections.defaultdict(set)
    test_writes: dict[str, set[str]] = collections.defaultdict(set)

    for path in sorted((ROOT / "src").rglob("*.cs")):
        rel = path.relative_to(ROOT).as_posix()
        if rel.startswith(DTO_PREFIXES) or "Dto" in path.name or "Dtos" in path.name:
            continue
        enclosing = ""
        for number, line in enumerate(path.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
            type_decl = TYPE_DECL.search(line)
            if type_decl:
                enclosing = type_decl.group(1)
            if DTO_TYPE.search(enclosing):
                continue
            match = SETTABLE.match(line)
            if match:
                declared.setdefault(match.group(1), {"name": match.group(1), "file": rel, "line": number,
                                                     "sig": line.strip(), "owner": enclosing})
                continue
            for write in WRITE.finditer(line):
                src_writes[write.group(1)].add(f"{rel}:{number}")
            bare = BARE_WRITE.match(line)
            if bare:
                src_writes[bare.group(1)].add(f"{rel}:{number}")

    for root in (ROOT / "tests", ROOT / "tools"):
        if not root.is_dir():
            continue
        for path in root.rglob("*.cs"):
            rel = path.relative_to(ROOT).as_posix()
            for number, line in enumerate(path.read_text(encoding="utf-8", errors="replace").splitlines(), 1):
                for write in WRITE.finditer(line):
                    test_writes[write.group(1)].add(f"{rel}:{number}")

    out: list[dict] = []
    for name, decl in declared.items():
        if name in src_writes or name not in test_writes:
            continue
        out.append({**decl, "tests": sorted(test_writes[name])})
    return out


def _rules():
    def has(name: str, *parts: str) -> bool:
        low = name.lower()
        return any(p in low for p in parts)

    return [
        # persistence and durability
        (lambda n, f: has(n, "persist", "snapshot", "durable", "flush", "drain", "deferred", "inflight", "in-flight")
         or has(n, "economy", "ledger", "itemobjectid") or "Persist" in n or "Snapshots" in n, "persistence"),
        (lambda n, f: n in {"PathForTests"}, "persistence"),
        (lambda n, f: has(n, "stage", "removedoutbox", "charactersnapshot"), "persistence"),
        # network / audience
        (lambda n, f: has(n, "netwatcher", "fanout", "knownlist", "watchers", "border", "request", "refusal",
                          "wakesignal", "submissionwake", "aoi", "refusals"), "network"),
        (lambda n, f: has(n, "moveplayercoords", "teleportplayer", "refreshmoving"), "network"),
        # time / tick
        (lambda n, f: has(n, "clock", "timer", "batchdelay", "holdworker", "bankedapply"), "time"),
        (lambda n, f: n.startswith(("Tick", "Advance", "Drive", "Bump", "EndHall", "ChangeManor", "RunDuel",
                                   "RunStep", "RunParty", "RunTrade", "StepSimulation", "RunCombat")), "time"),
        # randomness
        (lambda n, f: has(n, "roll", "random", "crit", "forcesuccess") or n == "ResetForTest", "random"),
        # combat pipeline
        (lambda n, f: has(n, "damage", "kill", "hit", "melee", "attack", "swing", "cast", "interrupt", "spoil",
                          "death", "abnormal", "buff", "skill", "revive", "heal", "aggro", "target", "soul",
                          "cubic", "shot", "cp"), "combat"),
        # world fixture setup
        (lambda n, f: n.startswith(("Spawn", "Place", "EnterAoi", "JoinParty", "Add", "Set", "Stage"))
         or has(n, "setplayerhp", "setfishmode"), "fixture"),
        # the remaining hooks read or force domain internals
        (lambda n, f: True, "state"),
    ]


RULES = _rules()


def declarations() -> list[dict]:
    """Every ``*ForTest``/``*ForTests`` declaration in src/, one entry per declaration line."""
    out: list[dict] = []
    for path in sorted(SRC.rglob("*.cs")):
        text = path.read_text(encoding="utf-8", errors="replace")
        for number, line in enumerate(text.splitlines(), 1):
            stripped = line.lstrip()
            if stripped.startswith(("//", "///", "*", "/*")):
                continue
            if not MODIFIERS.match(line):
                continue
            match = HOOK_NAME.search(line)
            if not match:
                continue
            head = line[:match.start()]
            if "(" in head or "=>" in head:
                # The name sits inside a body: ``public override bool InSiegeZone() => world.InSiegeZoneForTests(x)``
                # or a local call. That is a usage, not a declaration.
                continue
            after = line[match.end():].lstrip()
            if not any(after.startswith(prefix) for prefix in MEMBER_CONTINUES):
                continue
            out.append({
                "name": match.group(1),
                "file": path.relative_to(ROOT).as_posix(),
                "line": number,
                "text": stripped,
            })
    return out


def usages(hooks: set[str]) -> dict[str, set[str]]:
    """Which test (or tool) files name each hook. One pass per file: every ``*ForTest`` token it contains."""
    found: dict[str, set[str]] = collections.defaultdict(set)
    for root in (ROOT / "tests", ROOT / "tools"):
        if not root.is_dir():
            continue
        for path in root.rglob("*.cs"):
            text = path.read_text(encoding="utf-8", errors="replace")
            for match in HOOK_NAME.finditer(text):
                name = match.group(1)
                if name in hooks:
                    found[name].add(path.relative_to(ROOT).as_posix())
    return found


def member_bodies(decls: list[dict]) -> dict[str, dict[str, list[str]]]:
    """``file → {hook name → its own body lines, declaration excluded}``.

    The body ends at the first line where braces balance again and the member is syntactically complete: an
    expression body (`=> Foo();`), an auto-property (`{ get; set; }`), a field (`;`), or a block (`{ … }`). Getting
    this right matters twice: a reference to a hook from **inside another hook** is not production use, and a hook
    that only forwards to another hook leaves in the same batch as its target.
    """
    by_file: dict[str, list[dict]] = collections.defaultdict(list)
    for decl in decls:
        by_file[decl["file"]].append(decl)

    bodies: dict[str, dict[str, list[str]]] = {}
    for rel, members in by_file.items():
        lines = (ROOT / rel).read_text(encoding="utf-8", errors="replace").splitlines()
        members.sort(key=lambda d: d["line"])
        out: dict[str, list[str]] = {}
        for index, member in enumerate(members):
            stop = members[index + 1]["line"] - 1 if index + 1 < len(members) else len(lines)
            declaration = lines[member["line"] - 1]
            # An expression body keeps its content on the declaration line: `internal int XForTest => _x.Count;`
            after_name = declaration.split(member["name"], 1)[-1]
            body: list[str] = [after_name] if "=>" in after_name else []
            depth = declaration.count("{") - declaration.count("}")
            finished = depth == 0 and declaration.rstrip().endswith(";")
            if not finished and "=>" in after_name:
                finished = after_name.rstrip().endswith(";")
            if not finished:
                for number in range(member["line"] + 1, stop + 1):
                    line = lines[number - 1]
                    depth += line.count("{") - line.count("}")
                    body.append(line)
                    if depth == 0 and (line.rstrip().endswith(";") or line.rstrip().endswith("}")):
                        break
            out[member["name"]] = body
        bodies[rel] = out
    return bodies


def hook_spans(decls: list[dict]) -> dict[str, list[tuple[int, int]]]:
    """``file → [(first line, last line)]`` of each hook member, used to tell shipping code from hook bodies."""
    by_file: dict[str, list[dict]] = collections.defaultdict(list)
    for decl in decls:
        by_file[decl["file"]].append(decl)

    spans: dict[str, list[tuple[int, int]]] = {}
    for rel, members in by_file.items():
        lines = (ROOT / rel).read_text(encoding="utf-8", errors="replace").splitlines()
        members.sort(key=lambda d: d["line"])
        out: list[tuple[int, int]] = []
        for index, member in enumerate(members):
            stop = members[index + 1]["line"] - 1 if index + 1 < len(members) else len(lines)
            depth = 0
            end = member["line"]
            for number in range(member["line"], stop + 1):
                line = lines[number - 1]
                depth += line.count("{") - line.count("}")
                end = number
                if depth == 0 and (line.rstrip().endswith(";") or line.rstrip().endswith("}")):
                    break
            out.append((member["line"], end))
        spans[rel] = out
    return spans


def production_sites(hooks: set[str], decls: list[dict]) -> dict[str, set[str]]:
    """Hook names referenced from src/ by code that is not itself a hook — i.e. by shipping code."""
    owned = {(d["file"], d["line"]): d["name"] for d in decls}
    spans = hook_spans(decls)
    found: dict[str, set[str]] = collections.defaultdict(set)
    for path in sorted(SRC.rglob("*.cs")):
        rel = path.relative_to(ROOT).as_posix()
        body = spans.get(rel, [])
        text = path.read_text(encoding="utf-8", errors="replace")
        for number, line in enumerate(text.splitlines(), 1):
            if any(start <= number <= end for start, end in body):
                continue
            for match in HOOK_NAME.finditer(line):
                name = match.group(1)
                if name not in hooks or owned.get((rel, number)) == name:
                    continue
                found[name].add(f"{rel}:{number}")
    return found


def hook_forwarding(decls: list[dict]) -> dict[str, set[str]]:
    """Hook → other hooks its own body names.

    A hook that is only a thin forwarder to another hook is as dangerous as the one it forwards to: ``SetNamesForTest``
    is one line over ``SetPolicyForTest`` and has to leave in the same batch. Without this, a forwarder looks like a
    harmless leaf.
    """
    forwarding: dict[str, set[str]] = collections.defaultdict(set)
    for names in member_bodies(decls).values():
        for name, body in names.items():
            for line in body:
                for match in HOOK_NAME.finditer(line):
                    if match.group(1) != name:
                        forwarding[name].add(match.group(1))
    return forwarding


def shunt_of(name: str, file: str, prod: set[str]) -> str:
    if prod or name in DANGEROUS_PUBLIC:
        return "dangerous"
    if name in FORCED_SHUNT:
        return FORCED_SHUNT[name]
    for predicate, shunt in RULES:
        if predicate(name, file):
            return shunt
    return "state"


def size_of(shunt: str, tests: int) -> str:
    """S — one call site and an existing seam; M — a seam this subsystem lacks; L — a new port plus many tests."""
    base = {"dangerous": "M", "fixture": "S", "time": "S", "network": "S", "combat": "S"}.get(shunt, "M")
    if tests >= 3:
        base = {"S": "M", "M": "L"}.get(base, base)
    if tests >= 10:
        base = "L"
    return base


def removal_of(name: str, shunt: str) -> tuple[str, str]:
    """(tag, text) — a real API exists / a shared seam is needed / the test must use observable behaviour."""
    if name in REMOVAL:
        return REMOVAL[name]
    tag = REMOVAL_TAG[shunt]
    return tag, SHUNTS[shunt][2]


# The issue's own vocabulary — time, random, DB, network, internal state — as one short phrase per hook. The long
# explanation lives once per group (SHUNTS); the row only says which of those five this hook actually replaces.
SUBSTITUTES = {
    "dangerous": "production behaviour",
    "time": "time — the clock or one simulation step",
    "random": "randomness — a roll",
    "persistence": "DB/disk — persistence and durability",
    "network": "network — who received what",
    "combat": "the combat pipeline",
    "fixture": "world fixture — spawn/placement setup",
}
FORCE_VERBS = ("tryset", "set", "activate", "commit", "grant", "note", "apply", "remove", "create", "reset",
               "change", "reload", "force", "decay", "despawn", "end", "bump", "join", "leave", "add", "clear",
               "open", "close")
READ_WORDS = ("count", "list", "boats", "players", "ledger", "index", "exists", "find", "npc",
              "templates", "settings", "summon", "entity", "backlog", "slots", "status", "info")


def substitutes_of(name: str, shunt: str) -> str:
    """One of the issue's five buckets, inferred from the hook that has no explicit mapping."""
    if shunt in SUBSTITUTES:
        return SUBSTITUTES[shunt]
    low = name.lower()
    if low.startswith(FORCE_VERBS):
        return "internal state — forces a domain transition"
    if any(word in low for word in READ_WORDS):
        return "internal state — reads a collection/index"
    return "internal state"


def state_domains(rows: list[dict]) -> list[tuple[str, list[dict]]]:
    """Split the `state` batch per domain, so each sub-PR is small enough to review on its own."""
    groups: list[tuple[str, tuple[str, ...]]] = [
        ("clan, pledge, halls", ("clan", "pledge", "ally", "hall", "warehouse", "crest", "subunit")),
        ("siege, castle, doors", ("siege", "castle", "door", "artifact", "circlet", "mercenary")),
        ("pets, summons, cubics", ("pet", "summon", "cubic", "servitor")),
        ("fishing, lottery, manor, mammon", ("fish", "lottery", "loto", "manor", "mammon", "herb")),
        ("movement, regions, pathfinding", ("path", "movement", "region", "border", "boat", "leash", "teleport")),
        ("telemetry, enter, packets", ("telemetry", "enter", "ingress", "submission", "packet", "session")),
        ("social, trade, party, wedding", ("social", "chat", "friend", "trade", "party", "wedding", "duel")),
    ]
    assigned: dict[str, list[dict]] = {label: [] for label, _ in groups}
    rest: list[dict] = []
    for row in (r for r in rows if r["shunt"] == "state"):
        low = (row["name"] + " " + row["file"]).lower()
        for label, keys in groups:
            if any(key in low for key in keys):
                assigned[label].append(row)
                break
        else:
            rest.append(row)
    out = [(label, members) for label, members in assigned.items() if members]
    if rest:
        out.append(("other domain state", rest))
    return out


def collect() -> list[dict]:
    decls = declarations()
    names = {d["name"] for d in decls}
    usage = usages(names)
    prod = production_sites(names, decls)
    forwarding = hook_forwarding(decls)
    merged: dict[tuple[str, str], dict] = {}
    for d in decls:
        key = (d["file"], d["name"])
        row = merged.setdefault(key, {
            "name": d["name"], "file": d["file"], "lines": [], "sig": d["text"],
            "usage": sorted(usage.get(d["name"], ())), "prod": sorted(prod.get(d["name"], ())),
        })
        row["lines"].append(d["line"])
    rows = list(merged.values())
    dangerous = set(DANGEROUS_PUBLIC) | {row["name"] for row in rows if row["prod"]}
    for row in rows:
        row["shunt"] = "dangerous" if row["name"] in dangerous else shunt_of(row["name"], row["file"], set())
        row["forwards"] = sorted(forwarding.get(row["name"], set()) & names - {row["name"]})
        row["size"] = size_of(row["shunt"], len(row["usage"]))
        row["dead"] = row["shunt"] != "dangerous" and not row["usage"] and not row["prod"]
        row["removal"] = removal_of(row["name"], row["shunt"])
    # A dead hook is often still reachable — from another hook. Recording the callers separates «nothing names it at
    # all» from «only a hook names it», which is what tells the reader whether deleting it is a one-line diff.
    callers: dict[str, set[str]] = collections.defaultdict(set)
    for source, targets in forwarding.items():
        for target in targets:
            callers[target].add(source)
    for row in rows:
        row["callers"] = sorted(callers.get(row["name"], set()) & names - {row["name"]})
    return rows


def baseline_keys(rows: list[dict]) -> list[str]:
    return sorted(f"{row['file']}:{row['name']}" for row in rows)


def cmd_check(argv: list[str]) -> int:
    rows = collect()
    current = baseline_keys(rows)
    if not BASELINE.exists():
        print(f"{BASELINE.relative_to(ROOT)} is missing: it is the frozen list this guard compares against.",
              file=sys.stderr)
        return 1
    frozen = [line.strip() for line in BASELINE.read_text(encoding="utf-8").splitlines()
              if line.strip() and not line.startswith("#")]
    added = sorted(set(current) - set(frozen))
    removed = sorted(set(frozen) - set(current))
    if added:
        print(f"new test-only hook(s) in src/: {len(added)} (baseline {len(frozen)}, now {len(current)})",
              file=sys.stderr)
        for key in added:
            path, name = key.rsplit(":", 1)
            first = next(row for row in rows if row["file"] == path and row["name"] == name)
            print(f"  {path}:{first['lines'][0]}: {name}  [{first['shunt']}, {first['size']}]", file=sys.stderr)
        print("\nProduction code may not grow a *ForTest/*ForTests hook. Use a real seam instead: an existing port "
              "(IZoneTime, IRegionRandom, the NetBridge fake), a new shared one (a persistence worker port), or the "
              "real command/packet entry. If one is genuinely unavoidable, add it to "
              f"{BASELINE.relative_to(ROOT)} in the same commit and say why in the PR.", file=sys.stderr)
        return 1
    if removed:
        print(f"{len(removed)} hook(s) left the code but are still in the baseline. Good — the count may only go "
              f"down. Rewrite {BASELINE.relative_to(ROOT)} in this commit so the guard keeps the smaller number "
              f"(python3 scripts/check-for-tests-hooks.py --write-baseline).", file=sys.stderr)
        for key in removed:
            print(f"  - {key}", file=sys.stderr)
        return 1
    print(f"for-tests hooks: {len(current)} at baseline, unchanged")
    return 0


def cmd_write_doc() -> int:
    rows = collect()
    by_shunt = collections.Counter(row["shunt"] for row in rows)
    decl_count = sum(len(row["lines"]) for row in rows)
    dead = [row for row in rows if row["dead"]]
    used = [row for row in rows if not row["dead"]]
    seams = documented_seams()
    hook_names = {row["name"] for row in rows}
    # A setter already counted as a `*ForTest` hook belongs in the frozen table, not twice.
    setters = [s for s in test_only_setters() if s["name"] not in hook_names]
    setters = [s for s in setters if s["name"] not in {seam["name"] for seam in seams}]
    lines: list[str] = []
    add = lines.append

    add("# Test-only hooks in production code — audit (#1225)")
    add("")
    add("A **test-only hook** is a member of `src/` whose name declares that it exists for tests: `*ForTest` or")
    add("`*ForTests` — methods, properties, fields, constructors. This file is generated from the same scan as the")
    add("guard: `python3 scripts/check-for-tests-hooks.py --write-doc`; `--check`")
    add("(`.github/workflows/for-tests-hooks.yml`) fails when a new one appears. The count may only go down.")
    add("")
    add("A hook is not a category of its own. It is the visible end of a **missing seam** — no clock, no random")
    add("source, no persistence port — or of a test reaching into world internals instead of using the entry a")
    add("client uses. So the inventory is grouped by the seam that removes them, and each removal batch below is")
    add("one PR per seam, not one PR per hook.")
    add("")
    add("## Counts")
    add("")
    add("| measure | value |")
    add("|---|---|")
    add(f"| declarations `*ForTest` / `*ForTests` in `src/` | **{decl_count}** |")
    add(f"| distinct hooks (file + name) | **{len(rows)}** |")
    add(f"| frozen in `docs/audit/for-tests-hooks.baseline.txt` | **{len(rows)}** |")
    add(f"| referenced by at least one test or tool | {len(used)} |")
    add(f"| referenced by nothing (dead) | {len(dead)} |")
    add(f"| reachable from production code (`dangerous`) | {by_shunt['dangerous']} |")
    add(f"| test seams **without** `ForTest` in the name (below) | {len(seams) + len(setters)} |")
    add("")
    add("The issue estimated ~106. A plain `rg ForTests src/` returns 104 **lines**, which misses every singular")
    add("`ForTest` hook, every overload and the field/property forms — that is why the numbers differ. The")
    add("declaration count above is the real number, and the baseline freezes it.")
    add("")
    add(f"Of the {len(rows)}, {by_shunt['dangerous']} are already on the production path (batch 1), {len(dead)} are dead (batch 0), and the remaining {len(rows) - by_shunt['dangerous'] - len(dead)} are")
    add("reached only from `tests/` and `tools/`.")
    add("")
    add("There was no baseline to compare against before this PR (`rg ForTests scripts/ .github/ tools/` finds")
    add("nothing), so there was no existing guard: this was the first one and it started at the then-current number.")
    add("")
    add("## Shunts — what a hook stands in for")
    add("")
    add("| shunt | hooks | what it substitutes | how the seam removes it |")
    add("|---|---|---|---|")
    for key, (label, sub, how) in SHUNTS.items():
        add(f"| `{key}` — {label} | {by_shunt[key]} | {sub} | {how} |")
    add("")
    add("Removal tag in the tables: **(a)** a real public API/port already exists; **(b)** a shared seam is needed")
    add("(`IZoneTime`/`IRegionRandom`/a persistence worker, one interface for the whole group); **(c)** the test checks")
    add("internals and must be rewritten against observable behaviour. Size: **S** one call site and an existing")
    add("seam, **M** a seam this subsystem lacks, **L** a new port plus many tests or a behaviour rewrite.")
    add("")

    # ---- unnamed seams
    add("## Test seams that are not named `ForTest`")
    add("")
    add("The issue also asked for test-only `internal`/`public` members that reach tests through `InternalsVisibleTo`")
    add("without saying so in the name. They are audited here but **not frozen**, because neither detector can key on a")
    add("stable identifier: the first one reads a docstring, the second infers «only tests write it», and both change")
    add("without a hook appearing. Naming them consistently is batch 1b of the plan — after that the same ratchet can")
    add("cover them.")
    add("")
    if seams:
        add("### Declared as a test seam in the docstring, with no shipping caller")
        add("")
        add("| member | file:line | what the docstring says |")
        add("|---|---|---|")
        for seam in sorted(seams, key=lambda s: (s["file"], s["line"])):
            note = seam["note"].replace("|", "\\|")
            add(f"| `{seam['name']}` | `{seam['file']}:{seam['line']}` | {note} |")
        add("")
    if setters:
        add("### Settable state members that only tests assign")
        add("")
        add("Production never writes these; a test assigns them directly. Some are legitimate configuration whose")
        add("production value comes from a default initializer or an env var — those only need the setter closed. The")
        add("rest are the same kind of seam as a `*ForTests` setter, just without the name.")
        add("")
        add("| member | file:line | written by |")
        add("|---|---|---|")
        for setter in sorted(setters, key=lambda s: (s["file"], s["line"])):
            tests = ", ".join(f"`{t.split('/')[-1]}`" for t in setter["tests"][:2])
            add(f"| `{setter['name']}` | `{setter['file']}:{setter['line']}` | {tests} |")
        add("")

    # ---- dangerous
    add("## First: hooks that change production behaviour")
    add("")
    add("These are read or invoked by `src/` itself — every start, every melee hit, every rendered page, every")
    add("atomic write. They change what production does (unbounded memory growth, a static callback in the")
    add("durability path, a **public** mutator any assembly can call), so they go first; every other batch is")
    add("cosmetic next to them.")
    add("")
    add("| hook | file:line | production use | what it changes | how to remove | S/M/L |")
    add("|---|---|---|---|---|---|")
    for row in sorted((r for r in rows if r["shunt"] == "dangerous"), key=lambda r: (r["file"], r["lines"][0])):
        sites = ", ".join(f"`{s}`" for s in row["prod"][:3]) or "—"
        note = NOTES.get(row["name"], "production reads or mutates state through the hook")
        tag, text = row["removal"]
        add(f"| `{row['name']}` | `{row['file']}:{row['lines'][0]}` | {sites} | {note} | ({tag}) {text} | {row['size']} |")
    add("")

    # ---- dead
    add("## Dead hooks (no test, no shipping caller)")
    add("")
    add("Nothing in `tests/`, `tools/` or shipping code references these. Deleting them is the cheapest batch and")
    add("shrinks the baseline immediately. «Only another hook calls it» still counts as dead: a chain of hooks that")
    add("only tests start is a hook chain, not production.")
    add("")
    add("| hook | file:line | called from another hook |")
    add("|---|---|---|")
    for row in sorted(dead, key=lambda r: (r["file"], r["lines"][0])):
        via = ", ".join(f"`{n}`" for n in row["callers"]) or "—"
        add(f"| `{row['name']}` | `{row['file']}:{row['lines'][0]}` | {via} |")
    add("")

    # ---- full inventory
    add("## Full inventory, grouped by shunt")
    add("")
    add("`tests` is how many test/tool files name the hook (up to three listed).")
    add("")
    for key in ("dangerous", "time", "random", "persistence", "network", "combat", "fixture", "state"):
        group = sorted((r for r in rows if r["shunt"] == key), key=lambda r: (r["file"], r["lines"][0]))
        if not group:
            continue
        add(f"### {SHUNTS[key][0]} (`{key}`) — {len(group)}")
        add("")
        add(f"**What they stand in for:** {SHUNTS[key][1]}.")
        add("")
        add("| hook | file:line | tests using it | substitutes | how it leaves `src/` | S/M/L |")
        add("|---|---|---|---|---|---|")
        for row in group:
            tests = row["usage"]
            tests_cell = f"{len(tests)}: " + ", ".join(f"`{t.split('/')[-1]}`" for t in tests[:3]) if tests else "—"
            tag, text = row["removal"]
            add(f"| `{row['name']}` | `{row['file']}:{row['lines'][0]}` | {tests_cell} | "
                f"{substitutes_of(row['name'], key)} | ({tag}) {text} | {row['size']} |")
        add("")

    # ---- batches
    add("## Order of removal — one PR per batch")
    add("")
    add("Each batch is one future PR and one seam. Do not mix shunts in a diff: a reviewer cannot judge a clock")
    add("change and a durability change side by side.")
    add("")
    add("The order is not «biggest group first». Batch 0 is free and lowers the baseline immediately. Batch 1 comes")
    add("next because those hooks already run in production, whatever their name says. After that the list goes from")
    add("the seam that already ships (`IZoneTime`) to the ones that need a new port, and leaves the largest, most")
    add("varied group for last, split per domain.")
    add("")
    add("| # | batch | hooks | seam / mechanism | why this order |")
    add("|---|---|---|---|---|")
    add(f"| 0 | delete dead hooks | {len(dead)} | none — delete | no behaviour to preserve; shrinks the baseline first |")
    add(f"| 1 | production behaviour under a test name | {by_shunt['dangerous']} | observation to the real port (packet, log, `CombatTrace`), mutation to the real command path, static policy to an injected port | these run in production **today** |")
    add(f"| 1b | name the unnamed seams | {len(seams) + len(setters)} | rename to `*ForTest`/`*ForTests` or close the setter; no behaviour change | a rename puts them under the same ratchet, so they cannot regrow either |")
    if by_shunt["persistence"]:
        add(f"| 2 | persistence and durability | {by_shunt['persistence']} | one `IPersistWorker` (`Start/Stop/Pause/Resume/Drain/LastWriterThreadId`) + a file-write port replacing the static `AtomicJsonFile` callbacks | one worker covers the whole group, and the static callbacks are a cross-world global |")
    if by_shunt["time"]:
        add(f"| 3 | clock and tick | {by_shunt['time']} | `IZoneTime` (already exists) + one public `Tick(TimeSpan)` per subsystem | the port ships; most tick hooks only mean «run one step now» |")
    if by_shunt["network"]:
        add(f"| 4 | network observation | {by_shunt['network']} | assert on recorded `NetBridge` packets | the fake already records packets; the hooks read world indexes instead |")
    if by_shunt["combat"]:
        add(f"| 5 | combat pipeline | {by_shunt['combat']} | drive `AttackRequest`/death/NPC think, or assert on `CombatTrace` | combat hooks are the bulk of the test-injected shortcuts and share one entry |")
    if by_shunt["fixture"]:
        add(f"| 6 | world fixtures | {by_shunt['fixture']} | world builder in the test project | no production seam: test setup leaves `src/` entirely |")
    if by_shunt["state"]:
        add("| 7 | domain state — split per domain | " + str(by_shunt["state"]) + " | real command/bypass entry per domain, or observable assertions | largest and most varied; a single PR for it would be unreviewable |")
    if by_shunt["random"]:
        add(f"| 8 | randomness | {by_shunt['random']} | `IRandom` threaded into the rolling subsystem | needs a new interface; smallest count |")
    else:
        add("| — | randomness | 0 named hooks | no batch of its own | no `*ForTest` hook substitutes a roll. The random seam "
            "already exists (`IRegionRandom` with `SeededRegionRandom`), and the only test control over randomness is a "
            "settable `SoulCrystalRandom`/`forceSuccess` — both leave with their owner's batch |")
    add("")
    if by_shunt["state"]:
        add(f"Batch 7 splits into one PR per domain, because {by_shunt['state']} hooks in one diff cannot be reviewed:")
        add("")
        domains = state_domains(rows)
        for index, (label, members) in enumerate(domains, 1):
            names = ", ".join(f"`{m['name']}`" for m in members[:5])
            more = "" if len(members) <= 5 else f", +{len(members) - 5} more"
            add(f"- **7.{index} {label}** — {len(members)}: {names}{more}")
        add("")
    add("## How the guard works")
    add("")
    add("- `python3 scripts/check-for-tests-hooks.py --check` scans `src/` for declarations and compares `file:name`")
    add("  pairs with `docs/audit/for-tests-hooks.baseline.txt`. A new pair fails. A **removed** pair also fails until")
    add("  the baseline is rewritten in the same commit, so the file always equals the code and a shrink cannot be")
    add("  silently reverted later.")
    add("- `.github/workflows/for-tests-hooks.yml` runs it on every PR that touches `src/`, the baseline or the script,")
    add("  and on push to `dev`.")
    add("- Why a script and not a unit test: the scan is about `src/` alone, needs no build, runs in under a second")
    add("  and names the file, line and shunt in its failure message.")
    add("")

    text = "\n".join(lines) + "\n"
    DOC.parent.mkdir(parents=True, exist_ok=True)
    DOC.write_text(text, encoding="utf-8")
    print(f"wrote {DOC.relative_to(ROOT)}: {len(rows)} hooks, {decl_count} declarations")
    return 0


def cmd_baseline() -> int:
    rows = collect()
    keys = baseline_keys(rows)
    BASELINE.parent.mkdir(parents=True, exist_ok=True)
    header = [
        "# Test-only hooks frozen by scripts/check-for-tests-hooks.py (issue #1225).",
        "# One `src/path.cs:MemberName` per line, sorted. The count may only go down: a PR that removes",
        "# a hook rewrites this file in the same commit; a PR that adds one fails the check.",
    ]
    BASELINE.write_text("\n".join(header + keys) + "\n", encoding="utf-8")
    print(f"wrote {BASELINE.relative_to(ROOT)}: {len(keys)} hooks")
    return 0


def main(argv: list[str]) -> int:
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    mode = parser.add_mutually_exclusive_group()
    mode.add_argument("--check", action="store_true", help="fail when a new hook appears")
    mode.add_argument("--write-doc", action="store_true", help="regenerate docs/audit/for-tests-hooks.md")
    mode.add_argument("--write-baseline", action="store_true", help="freeze the current hooks")
    args = parser.parse_args(argv)

    if args.write_doc:
        return cmd_write_doc()
    if args.write_baseline:
        return cmd_baseline()
    return cmd_check(argv)


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
