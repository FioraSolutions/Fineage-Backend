#!/usr/bin/env python3
"""Pinned aCis Interlude C6 death config -> data/xp-percent-lost.json.

aCis L2PcInstance.deathPenalty uses tier percents 7 / 4 / 2 (not Mobius playerXpPercentLost.xml).
DeathPenaltyChance and respawn restore fractions follow the reference players config defaults.
"""
import json
import pathlib

ROOT = pathlib.Path(__file__).resolve().parents[1]
TARGET = ROOT / "data/xp-percent-lost.json"

TIER_LOW = 7.0
TIER_MID = 4.0
TIER_HIGH = 2.0
MID_LEVEL = 40
HIGH_LEVEL = 76
DEFAULT_DEATH_PENALTY_CHANCE = 20
DEFAULT_RESPAWN_HP = 0.65
DEFAULT_RESPAWN_MP = 0.0
MAX_LEVEL = 80


def acis_percent(level: int) -> float:
    if level >= HIGH_LEVEL:
        return TIER_HIGH
    if level >= MID_LEVEL:
        return TIER_MID
    return TIER_LOW


def main() -> None:
    payload = {
        "schema": "acis-death-exp-c6",
        "reference": (
            "aCis Interlude C6 L2PcInstance.deathPenalty: tier percents 7% (<40), 4% (40-75), 2% (76+); "
            "karma uses Config.RATE_KARMA_EXP_LOST; festival / clan war / siege zone divide by 4. "
            "deathPenaltyChance is players.properties DeathPenaltyChance (Config.DEATH_PENALTY_CHANCE). "
            "respawnRestoreHp/respawnRestoreMp are respawn restore fractions (Creature.doRevive)."
        ),
        "deathPenaltyChance": DEFAULT_DEATH_PENALTY_CHANCE,
        "respawnRestoreHp": DEFAULT_RESPAWN_HP,
        "respawnRestoreMp": DEFAULT_RESPAWN_MP,
        "perLevel": {str(level): acis_percent(level) for level in range(1, MAX_LEVEL + 1)},
    }
    TARGET.write_text(json.dumps(payload, indent=1) + "\n", encoding="utf-8")
    print(f"wrote {TARGET.relative_to(ROOT)}: schema=acis-death-exp-c6, levels={MAX_LEVEL}")


if __name__ == "__main__":
    main()