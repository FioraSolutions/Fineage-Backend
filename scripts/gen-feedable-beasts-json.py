#!/usr/bin/env python3
"""Emit data/feedable-beasts.json from aCis Interlude C6 FeedableBeasts.java tables."""
from __future__ import annotations

import json
from pathlib import Path

GOLDEN = 6643
CRYSTAL = 6644

TEXT = [
    [
        "What did you just do to me?",
        "Are you trying to tame me? Don't do that!",
        "Don't give such a thing. You can endanger yourself!",
        "Yuck! What is this? It tastes terrible!",
        "I'm hungry. Give me a little more, please!",
        "What is this? Is this edible?",
        "Don't worry about me.",
        "Thank you! That was delicious!",
        "I think I am starting to like you!",
        "Eeeeek! Eeeeek!",
    ],
    [
        "Don't keep trying to tame me! I don't want to be tamed!",
        "It is just food to me although it may also be your hand.",
        "If I keep eating like this won't I become fat? Chomp Chomp!",
        "Why do you keep feeding me?",
        "Don't trust me. I'm afraid I may betray you later.",
    ],
    [
        "Grrrrr!",
        "You brought this upon yourself!",
        "I feel strange. I keep having these evil thoughts.",
        "Alas! So this is how it all ends.",
        "I don't feel so good. Oh my mind is very troubled.",
    ],
]

TAMED_TEXT = [
    "$s1, so what do you think it is like to be tamed?",
    "$s1, whenever I see spice I think I will miss your hand that used to feed it to me.",
    "$s1, don't go to the village. I don't have the strength to follow you.",
    "Thank you for trusting me, $s1! I hope I will be helpful to you.",
    "$s1, will I be able to help you?",
    "I guess it's just my animal magnetism.",
    "Too much spicy food makes me sweat like a beast.",
    "Animals need love too.",
]

MAD_COW = {
    21824: 21468,
    21825: 21469,
    21826: 21487,
    21827: 21488,
    21828: 21506,
    21829: 21507,
}

TAMED = [16013, 16014, 16015, 16016, 16017, 16018]

FEEDABLE = (
    list(range(21451, 21508))
    + list(range(21824, 21830))
    + TAMED
)

# npcId -> GrowthCapableMob (merged food tables per aCis constructor)
growth: dict[int, dict] = {}


def put(npc_id: int, level: int, chance: int, golden=None, crystal=None, stage2=None):
    row = growth.setdefault(npc_id, {"growthLevel": level, "growthChancePercent": chance})
    if golden is not None:
        row["golden"] = golden
    if crystal is not None:
        row["crystal"] = crystal
    if stage2 is not None:
        row["stage2"] = stage2


# --- Kookaburra ---
K0g = [21452, 21453, 21454, 21455]
K0c = [21456, 21457, 21458, 21459]
put(21451, 0, 100, golden=K0g, crystal=K0c)

K1g1 = [21460, 21462]
K1g2 = [21461, 21463]
K1c1 = [21464, 21466]
K1c2 = [21465, 21467]
for nid in (21452, 21454):
    put(nid, 1, 40, golden=K1g1)
for nid in (21453, 21455):
    put(nid, 1, 40, golden=K1g2)
for nid in (21456, 21458):
    put(nid, 1, 40, crystal=K1c1)
for nid in (21457, 21459):
    put(nid, 1, 40, crystal=K1c2)

K2_1 = {"wild": [21468, 21824], "tamedFighter": 16017, "tamedMage": 16018}
K2_2 = {"wild": [21469, 21825], "tamedFighter": 16017, "tamedMage": 16018}
for nid in (21460, 21462):
    put(nid, 2, 25, golden=K2_1, stage2=True)
for nid in (21461, 21463):
    put(nid, 2, 25, golden=K2_2, stage2=True)
for nid in (21464, 21466):
    put(nid, 2, 25, crystal=K2_1, stage2=True)
for nid in (21465, 21467):
    put(nid, 2, 25, crystal=K2_2, stage2=True)

# --- Buffalo ---
B0g = [21471, 21472, 21473, 21474]
B0c = [21475, 21476, 21477, 21478]
put(21470, 0, 100, golden=B0g, crystal=B0c)

B1g1 = [21479, 21481]
B1g2 = [21481, 21482]
B1c1 = [21483, 21485]
B1c2 = [21484, 21486]
for nid in (21471, 21473):
    put(nid, 1, 40, golden=B1g1)
for nid in (21472, 21474):
    put(nid, 1, 40, golden=B1g2)
for nid in (21475, 21477):
    put(nid, 1, 40, crystal=B1c1)
for nid in (21476, 21478):
    put(nid, 1, 40, crystal=B1c2)

B2_1 = {"wild": [21487, 21826], "tamedFighter": 16013, "tamedMage": 16014}
B2_2 = {"wild": [21488, 21827], "tamedFighter": 16013, "tamedMage": 16014}
for nid in (21479, 21481):
    put(nid, 2, 25, golden=B2_1, stage2=True)
for nid in (21480, 21482):
    put(nid, 2, 25, golden=B2_2, stage2=True)
for nid in (21483, 21485):
    put(nid, 2, 25, crystal=B2_1, stage2=True)
for nid in (21484, 21486):
    put(nid, 2, 25, crystal=B2_2, stage2=True)

# --- Cougar ---
C0g = [21490, 21491, 21492, 21493]
C0c = [21494, 21495, 21496, 21497]
put(21489, 0, 100, golden=C0g, crystal=C0c)

C1g1 = [21498, 21500]
C1g2 = [21499, 21501]
C1c1 = [21502, 21504]
C1c2 = [21503, 21505]
for nid in (21490, 21492):
    put(nid, 1, 40, golden=C1g1)
for nid in (21491, 21493):
    put(nid, 1, 40, golden=C1g2)
for nid in (21494, 21496):
    put(nid, 1, 40, crystal=C1c1)
for nid in (21495, 21497):
    put(nid, 1, 40, crystal=C1c2)

C2_1 = {"wild": [21506, 21828], "tamedFighter": 16015, "tamedMage": 16016}
C2_2 = {"wild": [21507, 21829], "tamedFighter": 16015, "tamedMage": 16016}
for nid in (21498, 21500):
    put(nid, 2, 25, golden=C2_1, stage2=True)
for nid in (21499, 21501):
    put(nid, 2, 25, golden=C2_2, stage2=True)
for nid in (21502, 21504):
    put(nid, 2, 25, crystal=C2_1, stage2=True)
for nid in (21503, 21505):
    put(nid, 2, 25, crystal=C2_2, stage2=True)


def normalize_row(npc_id: int, raw: dict) -> dict:
    out = {
        "npcId": npc_id,
        "growthLevel": raw["growthLevel"],
        "growthChancePercent": raw["growthChancePercent"],
    }
    if raw.get("stage2"):
        if "golden" in raw:
            out["goldenStage2"] = raw["golden"]
        if "crystal" in raw:
            out["crystalStage2"] = raw["crystal"]
    else:
        if "golden" in raw:
            out["goldenRandom"] = raw["golden"]
        if "crystal" in raw:
            out["crystalRandom"] = raw["crystal"]
    return out


growth_rows = [normalize_row(nid, growth[nid]) for nid in sorted(growth)]

doc = {
    "schema": "feedable-beasts-acis-interlude-c6",
    "goldenSpiceSkillId": 2188,
    "crystalSpiceSkillId": 2189,
    "goldenSpiceItemId": GOLDEN,
    "crystalSpiceItemId": CRYSTAL,
    "feedableBeastNpcIds": FEEDABLE,
    "tamedBeastNpcIds": TAMED,
    "madCowPolymorph": [{"fromNpcId": k, "toNpcId": v} for k, v in sorted(MAD_COW.items())],
    "growthChatByStage": TEXT,
    "tamedChatLines": TAMED_TEXT,
    "growthRows": growth_rows,
}

out = Path(__file__).resolve().parents[1] / "data" / "feedable-beasts.json"
out.write_text(json.dumps(doc, indent=2) + "\n", encoding="utf-8")
print(f"wrote {out} ({len(growth_rows)} growth rows)")