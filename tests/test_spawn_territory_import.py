#!/usr/bin/env python3
"""Unit tests for aCis/Mobius territory spawn import helpers."""
from __future__ import annotations

import json
import pathlib
import sys
import unittest
import xml.etree.ElementTree as ET

ROOT = pathlib.Path(__file__).resolve().parents[1]
sys.path.insert(0, str(ROOT / "tools"))
import import_region_spawns as irs  # noqa: E402


class SpawnTerritoryImportTests(unittest.TestCase):
    def test_parse_duration_seconds_accepts_mobius_suffixes(self) -> None:
        self.assertEqual(irs.parse_duration_seconds("25sec"), 25)
        self.assertEqual(irs.parse_duration_seconds("36hour"), 36 * 3600)

    def test_parse_territories_block_reads_c6_wrapper(self) -> None:
        xml = """
        <spawn name="z">
          <territories>
            <territory minZ="-10" maxZ="10">
              <node x="0" y="0" />
              <node x="10" y="0" />
              <node x="5" y="10" />
            </territory>
            <banned_territory minZ="-10" maxZ="10">
              <node x="2" y="2" />
              <node x="4" y="2" />
              <node x="3" y="4" />
            </banned_territory>
          </territories>
        </spawn>
        """
        spawn = ET.fromstring(xml)
        poly, banned = irs.parse_territories_block(spawn)
        self.assertEqual(1, len(poly))
        self.assertEqual(1, len(banned))
        terr = irs.territory_to_dict(poly[0], [irs.read_ring(banned[0])])
        self.assertEqual(-10, terr["minZ"])
        self.assertIn("banned", terr)

    def test_apply_territories_matches_rows_inside_polygon(self) -> None:
        xml = """
        <list>
          <spawn name="fixture_zone">
            <territories>
              <territory minZ="-100" maxZ="100">
                <node x="0" y="0" />
                <node x="100" y="0" />
                <node x="50" y="100" />
              </territory>
            </territories>
            <npc id="20432" count="2" respawnTime="25sec" />
          </spawn>
        </list>
        """
        tree = ET.fromstring(xml)
        rows = [
            {"objectId": 1, "npcId": 20432, "x": 10, "y": 20, "z": -100, "respawnDelaySeconds": 25, "respawnRandomSeconds": 0},
            {"objectId": 2, "npcId": 20432, "x": 30, "y": 40, "z": -100, "respawnDelaySeconds": 25, "respawnRandomSeconds": 0},
            {"objectId": 3, "npcId": 99, "x": 30, "y": 40, "z": -100, "respawnDelaySeconds": 25, "respawnRandomSeconds": 0},
        ]
        patched, problems = irs.apply_territories_from_tree(
            "fixture.xml",
            tree,
            rows,
            include_bosses=True,
            templates={20432, 99},
            names={20432: "Elpy", 99: "Other"},
            bosses=set(),
            check_only=False,
        )
        self.assertEqual([], problems)
        self.assertEqual(2, patched)
        self.assertTrue(all(row.get("territory") for row in rows[:2]))
        self.assertIsNone(rows[2].get("territory"))

    def test_row_in_territory_accepts_geo_z_between_min_and_max(self) -> None:
        poly = [(0, 0), (100, 0), (50, 100)]
        self.assertTrue(irs.row_in_territory({"x": 10, "y": 20, "z": -50}, poly, [], -100, 100))
        self.assertFalse(irs.row_in_territory({"x": 10, "y": 20, "z": -200}, poly, [], -100, 100))

    def test_assign_territory_overflow_attaches_extra_datapack_rows(self) -> None:
        xml = """
        <list>
          <spawn name="overflow">
            <territories>
              <territory minZ="-100" maxZ="100">
                <node x="0" y="0" />
                <node x="100" y="0" />
                <node x="50" y="100" />
              </territory>
            </territories>
            <npc id="20432" count="1" respawnTime="25sec" />
          </spawn>
        </list>
        """
        tree = ET.fromstring(xml)
        rows = [
            {"objectId": 1, "npcId": 20432, "x": 10, "y": 20, "z": -10, "respawnDelaySeconds": 25, "respawnRandomSeconds": 0},
            {"objectId": 2, "npcId": 20432, "x": 30, "y": 40, "z": -20, "respawnDelaySeconds": 25, "respawnRandomSeconds": 0},
        ]
        patched, _ = irs.apply_territories_from_tree(
            "fixture.xml",
            tree,
            rows,
            include_bosses=True,
            templates={20432},
            names={20432: "Elpy"},
            bosses=set(),
            check_only=False,
            assign_overflow=True,
        )
        self.assertEqual(2, patched)
        self.assertTrue(all(row.get("territory") for row in rows))


if __name__ == "__main__":
    unittest.main()