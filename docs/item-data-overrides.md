# Item data: sources and the one documented deviation

`data/items.json` weapon and armor rows, the etc-item prices, and `data/buylists.json` products are reproducible
from the pinned Mobius CT 0 Interlude commit (`PINNED_MOBIUS_COMMIT` in `tools/import_npc_templates.py`):

| Tool | Checks / writes |
|------|-----------------|
| `tools/import_item_stats.py <ct0>` | every Weapon/Armor row (name, icon, slot, type, price, weight, crystal grade/count, pAtk, mAtk, pAtkSpd, critRate, attackRange, randomDamage, soulshots, spiritshots, pDef, mDef, maxMp, shield stats, enchantable, sellable, `forNpc`, `temporary`) and the price of every etc row |
| `tools/import_buylist_prices.py <ct0>` | every buy list and product: price (XML price, else item price, CorrectPrices rule), count, restock |
| `tools/check_gm_shop_lists.py` | GM shop pages never list monster-only or developer items; `--client-root` checks the client icon file of every listed item |

`data/buylist-gm-additions.json` lists the products the GM shop carries beyond the XML (Mana Potion 728 in list 9928;
Thief Key 1661 and Cursed Bone 2508 in list 9978, free); they must stay in `buylists.json` at price 0.

Run without `--write` to check (CI: `.github/workflows/item-data-check.yml`), with `--write` to regenerate.

## Why the numbers changed

The old rows came from an older Mobius tree whose item prices, crystal counts and many stats were the High Five
ones (Short Sword 590, Sprite's Staff crystals 891). Interlude has Short Sword 768 and Sprite's Staff 8,680,000
adena / 1157 crystals, which is what the pinned commit carries.

## Client authority (`data/item-stat-client-authority.json`)

For 134 gear fields the pinned XML carries a later-chronicle number while the original client item tables
(`Weapongrp_interlude.txt`, `Armorgrp_interlude.txt`: `patt`, `matt`, `weight`) carry the Interlude one:

* 115 mage-weapon M.Atk values (XML +10%: Sprite's Staff 134, client and Interlude 122);
* 11 hero weapon P.Atk values (Infinity Blade XML 379, client and Interlude 297);
* 20 weights (shadow items: XML 3x the client value).

The Interlude pages on l2sanctum.net and la2wiki.com list the client values. The importer applies the file on top of
the XML, regenerates it with `--write --client-meta <l2-unity>/Assets/StreamingAssets/Data/Meta`, and `--check`
fails for a row whose XML value already equals the client value (stale) so the file can only shrink.

## Other documented equivalences

* `weapon_type DUALFIST` is stored as `fist` (Fineage `WeaponType` has no DualFist).
* bodypart `hair` stays `hair2` for the 25 face accessories (client Armorgrp body_part 18); the pinned XML folded the
  face slot into `hair`.
* The nine `<Race> Fist` weapons (ids 244-252) have no icon and are the bare-hand base of each class; they stay in
  `ClassTemplate`, not in the item catalog.
* Ids 6917, 8190 and 8689 have no `weapon_type` in the XML; their existing hand-written value is kept.
* The three `Monster Only(Shield of ...)` rows (6721, 6918, 6919) are filed as Weapon with bodypart `lhand` and shield
  stats; they are stored as shields (armor).

## GM shop

Mobius lists in its own GM shop (buy lists 9001-9053, 9925, ...):

* `for_npc` items (monster weapons: icon `icon.weapon_monster_i00`, the grey "Mon / WEAPONS" tile);
* 38 developer leftovers marked `<!-- A temporary item for Kamex -->` (ids 1295-1332): Lance 1303 and Knife 1305 with
  pAtk 30000, Great Sword 1299 with pAtk 200, and Bow 1307 with attack range 5000 (a real bow is 500).

`forNpc` and `temporary` are `items.json` flags; the items stay in the catalog because Mobius defines them, and
`tools/check_gm_shop_lists.py --write` removes them from the GM lists. Pet gear (`for_npc` too) stays on the single
"Pet Gear" page.
