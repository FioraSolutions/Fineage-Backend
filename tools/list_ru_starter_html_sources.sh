#!/usr/bin/env bash
# Lists English HTML sources mirrored under data/l10n/ru/html for the starter pack.
set -euo pipefail
ROOT="$(cd "$(dirname "$0")/.." && pwd)"
cd "$ROOT"
{
  find data/html/teleporter \( -name '30006*' -o -name '30134*' -o -name '30320*' -o -name '30540*' -o -name '30576*' \) -name '*.htm' | sort
  find data/html/merchant -name '3000[1-4].htm' | sort
  find data/html/warehouse \( -name '30005*' -o -name '30104*' -o -name '30322*' -o -name '30521*' -o -name '30522*' \) -name '*.htm' | sort
  find data/html/miss_queen -name '*.htm' | sort
  find data/html/newbie_travel -name '*.htm' | sort
  find data/html/npc_location_info \( -name '30598*' -o -name '30599*' -o -name '30601*' -o -name '30602*' -o -name '30600*' \) -name '*.htm' | sort
  for f in \
    00001_letters_of_love 00002_what_women_want 00003_will_the_seal_be_broken \
    00004_long_live_the_pa_agrio_lord 00005_miner_s_favor 00006_step_into_the_future \
    00007_a_trip_begins 00257_the_guard_is_busy 00260_orc_hunting 00261_collector_s_dream \
    00262_trade_with_the_ivory_tower 00265_bonds_of_slavery 00271_proof_of_valor \
    00273_invaders_of_the_holy_land; do
    find "data/quests/$f" -name '*.htm' | sort
  done
} > tools/ru_starter_html_sources.txt
wc -l tools/ru_starter_html_sources.txt