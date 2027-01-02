#!/usr/bin/env python3
"""Unit tests for tools/import_skill_combat.py (Mobius pin + aCis C6 lethal overrides)."""
from __future__ import annotations

import json
import pathlib
import sys
import unittest

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
import import_skill_combat as isc  # noqa: E402


class ImportSkillCombatTests(unittest.TestCase):
    def test_acis_override_rows_match_skill_combat_json(self) -> None:
        doc = json.loads((ROOT / "data" / "skill-combat.json").read_text(encoding="utf-8"))
        by_id = {r["skillId"]: r for r in doc["skills"]}
        for sid, spec in isc.ACIS_C6_LETHAL_OVERRIDES.items():
            row = by_id[sid]
            want: dict = {}
            isc.apply_acis_c6_lethal_override(want, sid)
            for key in ("fullLethal", "halfLethal"):
                self.assertEqual(want.get(key, 0), row.get(key, 0), f"skill {sid} {key}")

    def _lethal_field_mismatch(self, sid: int, row: dict, want: dict) -> list[str]:
        return [
            k
            for k in ("fullLethal", "halfLethal")
            if want.get(k, 0) != row.get(k, 0)
        ]

    def test_apply_override_replaces_mobius_lethal(self) -> None:
        want = {"fullLethal": 99, "halfLethal": 99}
        isc.apply_acis_c6_lethal_override(want, 30)
        self.assertEqual(want["halfLethal"], 7)
        self.assertNotIn("fullLethal", want)

    def test_lethal_guard_accepts_json_when_override_applied(self) -> None:
        row = {"halfLethal": 7}
        want = {"fullLethal": 12, "halfLethal": 12}
        isc.apply_acis_c6_lethal_override(want, 30)
        self.assertEqual([], self._lethal_field_mismatch(30, row, want))

    def test_lethal_guard_fails_when_json_drifts_from_override(self) -> None:
        row = {"fullLethal": 3, "halfLethal": 5}
        want = {"fullLethal": 99, "halfLethal": 99}
        isc.apply_acis_c6_lethal_override(want, 344)
        self.assertEqual(["fullLethal"], self._lethal_field_mismatch(344, row, want))


if __name__ == "__main__":
    unittest.main()