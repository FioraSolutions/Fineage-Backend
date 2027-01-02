# Combat parity vs L2J Mobius (Interlude)

## Done
- Melee range 80 (atkRange 40 + collisions), server moveToPawn approach / follow re-path.
- Server-authoritative hitTime: Attack swing broadcast, HP drops at timeAtk/2 (bow: the full timeAtk, `doAttackHitByBow` HitTask delay; dual/fist: timeAtk/4 and timeAtk/2) (PendingMeleeHit), range re-check at hit.
- Attack reuse from Pspd: `timeAtk = max(100, 500000 / pAtkSpd)` for players (class template) and NPCs (npcs.json `attackSpeed`).
- Physical damage core `76 * pAtk * proximity / pDef` (min 1, CT0 `Formulas.calcPhysDam`): proximity is 1 front, 1.1 side, 1.2 behind. Player template P.Atk vs NPC `defence physical`; NPC `attack physical` vs player template P.Def.
- npcs.json carries Mobius `pAtk`, `pDef`, `attackSpeed`, `attackRange` for all 6519 templates.
- Player stat pipeline (`ZoneWorld.PlayerStats`, also feeds UserInfo): template + henna + gear/passive base-stat funcs (aCis armor set 35xx) → bonus table; P.Atk = (weapon pAtk | fist) * STR bonus * levelMod; M.Atk = (weapon | base) * INT² * levelMod²; P.Def = (base − naked slot share + armor pDef) * levelMod (fighter 31/18/12/7/8/3/1, mystic chest 15 / legs 8, full armor covers legs); M.Def = (41 − jewel shares + jewel mDef) * MEN * levelMod; Pspd = (weapon | 300) * DEX; accuracy = sqrt(DEX)*6 + level; crit = base*10*DEX; levelMod = (lvl+89)/100.
- Weapon range: reach = weapon `attack_range` + attacker and target collision radii (Mobius `physRange + both radii`; `attack_range` is 40 sword/blunt/dagger/fist/dual, 80 pole, 500 bow, pinned by `WeaponAttackRangeParityTests`). items.json carries weapon pAtk/mAtk/pAtkSpd/critRate/attackRange/randomDamage and armor pDef/mDef from Mobius.
- Hit rolls (player and mob melee): calcHitMiss chance (80 + 2·(acc − eva))·10 ‰ clamped 200..980; acc/eva = base + sqrt(DEX)·6 + level (NPC base accuracy/evasion from npcs.json); crit = rate ‰ (player base·10·DEX, NPC critical·10·DEX, cap 500) → damage ×2 + Attack flag 0x20; miss → damage 0, flag 0x80, no HP/StatusUpdate, no hate on an NPC (Mobius onHitTimer: a miss only sends EVT_EVADED, a no-op; EVT_ATTACKED / hate are inside `!miss && damage > 0`; only the stance starts); spread × (1 + Rnd[−r, r]/100), r = weapon random_damage / player 10 / NPC random.
- Buff/debuff stat funcs: `data/skill-stat-effects.json` (372 Mobius non-passive skills, per-level mul/add/sub/set on pAtk, pDef, mAtk, mDef, pAtkSpd, mAtkSpd, accCombat, rEvas, critRate) folded from live abnormals into `PlayerStats` and NPC pAtk/pDef/Pspd/acc/eva/crit (set → mul → add). Abnormals store the casting skill level. Stat-changing buff applied/expired → V2 UserInfo refresh to self.
- Soulshots: UseItem on a soulshot (items.json `soulshot`/`shotGrade`) charges the equipped weapon if grades match, consuming weapon `soulshots` (SysMsg 337/338/339/342, MagicSkillUse 2039 glow, InventoryUpdate V2+Net). Next player swing doubles P.Atk, Attack flag 0x10|grade, charge cleared (also on weapon change).
- Beast soulshot / spiritshot (6645–6647): owner bag consumes `ssCount`/`spsCount` from servitor `npcs.json` `<shots>` or pet level rows in `pets.json` (re-read after level-up); charge lives on the summon entity; auto recharge uses the same pipeline as player shots (`ZoneWorldBeastShots` + PR #1517 cast spend / heal / debuff spirit timing). Shortage: auto → 1434 only; manual / enable-auto short → 1700/1701; blessed over plain upgrades charge, plain over blessed refused with no consume.
- Player queued casts (`pending-casts` after `pending-hits` + region commit recharge) and `TrySkillUse` → `ResolveDuePendingHit` both start the next magic cast only after auto spiritshot recharge; see `QueuedNukeAutoSpiritshotRechargeTests` (#1531).
- Shields: player LHand shield (sDef/rShld/−rEvas) and NPC `shieldDef/shieldRate`: calcShldUse rate·DEX (×1.3 vs bow); 5% perfect block → 1 dmg; block → P.Def + sDef; Attack flag 0x40.
- Mob AI: aggro/hate on hit, chase on timed mover, returnHome, retaliation; Die + 7 s corpse; cast hitTime + cast move lock.

## Remaining gaps (next slices)

Feature-level status lives in [`mobius-parity-matrix.md`](mobius-parity-matrix.md). Combat polish still open:

1. Stat pipeline leftovers: passive masteries beyond `using` kinds (hp/behind/zone conditions), Net PlayerStats combat-stat fields (status window refresh on buff), enchant bonuses on folded stats, dual/pole AoE, class-transfer base stats. Weight 4270 / grade 4267 / DP 5076 done.
2. calcPhysDam extras: shield facing angle, back/side crit position mods for blows, crit SystemMessages to attacker, MAGIC_SUCCESS_RES / attribute polish.
3. Bow: arrows consumption + Mobius bow reuse timing (`1500*345/Pspd`).
4. Skills outside `skill-combat.json` still use legacy `power + 10` stub; compound skill conditions skipped.
5. NPC SS / spiritshot stock+chance done (#257 / #259); MagicSkillUse SS glow (2154) and raid-boss materialize shot stock still open.
6. Wire: Unity client handler for `MagicSkillCanceled` `0x03AD` (zone emits on abort); clan war `RelationChanged` on declare/stop — PvP-flag-only relation polish open (#807).
7. Pets / summons — matrix #17 (largest remaining combat feature).
8. ~~Spoil Festival 302 / Sweeper Festival 444 (AoE)~~ — Spoil Festival 302 wired; Festive Sweeper 444 (`TARGET_AREA_CORPSE_MOB`, affectRange 200) sweeps spoiled corpses in radius via `CorpseAffectTargets`.

## Slice 6 — attack-skill damage and timing
- `data/skill-combat.json` (374 Mobius skills): power/mpConsume/mpInitialConsume per level, hit/cool/reuse, castRange.
- Physical skill: 76·(P.Atk·ss + power)·proximity/P.Def (shield roll applies); magic: 91·√M.Atk/M.Def·power.
- Hit/cool: players, NPCs, and summons share aCis <c>Creature.beginCast</c> (<c>AcisBeginCastTimes</c>): hit and cool each scale as t·333/speed (aCis <c>Formulas.calcAtkSpd</c>), magic spiritshot at cast start ×0.70, static hit time / signet rows unscaled, 500 ms hit floor when base hit ≥ 500; reuse t·333/speed. Initial MP at cast start, MP at launch.
- Skills outside the catalog keep the legacy power+10 stub.
- Gaps: magic crit/fail, spiritshots, skill crit; blow/energy use the physical formula; caster MP StatusUpdate V2-only.

## Slice 7 — passive masteries and per-mob attack range
- `data/skill-passives.json` (Mobius passive inventory + aCis-synced `<for>` funcs via `scripts/sync_acis_skill_stat_funcs.py`; Mobius bootstrap uses `scripts/gen_skill_passives.py` + shared `skill_stat_func_core`): stat funcs with optional `using`, `running`, `night`, `position`, etc.
- Known skills' passive funcs fold into the live player stat pipeline with buffs (set → mul → add).
- `using` follows Mobius ConditionUsingItemType: weapon kinds = right-hand type; LIGHT/HEAVY/MAGIC = chest type plus matching legs unless full-body; SHIELD = left-hand shield.
- NPC reach = max(40, template atkRange) + collision allowance (melee 80, archers 1140); chase stop and hit-timer reach use it.
- `atkCountMax` (Polearm Mastery 216, weapon 3599, Fell Swoop 421, Focus Attack 317 SET) folds via ordered `calcStat(0)` for pole splash cap; NPC passive skills not applied. (`weightLimit`/`weightPenalty`/`regHp`/`regMp` — slice 9.)

## Slice 8 — aggro range, hate list / clan help, attack stance on Net
- `npcs.json` gains Mobius `ai` aggroRange, clanHelpRange, clans, ignoreNpcIds.
- Aggressive mobs (isAggressive and aggroRange > 0) scan every 500 ms and attack the first live player inside aggroRange (3D).
- AggroList: hate += damage·100/(level+7) (min 1; aggro/clan call = 1; a miss adds none). The mob attacks the most hated valid attacker; when that one dies or leaves, it switches to the next; empty list → disengage.
- Disengage (`GoActiveAfterFight`, #1104): Mobius has no "return home" state — losing the last target goes to `AI_INTENTION_ACTIVE` (`AttackableAI.java:797-802`), and `thinkActive` starts the walk back only past `MaxDriftRange = 300` of the spawn (`AttackableAI.java:625-631`, `NPC.ini`). Inside that box the mob just stands: it does not invent a short walk to the exact spawn point. Arrival ends the walk (`CreatureAI.onEvtArrived` → `ACTIVE`, `CreatureAI.java:717-724`), so the flag never outlives the trip. `returnHome` clears hate *and* the damage shares (`clearAggroList`, `Attackable.java:1141/:1685`) and never heals. Same entry point serves the `reduceHate`/`stopHating` path. Tests: `ReturnHomeClearsAggroTests`; scenes `return-target-out-of-forget-range`, `return-drifted-walks-home`, `return-clears-hate`, `activation-returning-stays-awake`.
- Death (Mobius `Creature.doDie`, `Attackable.java:876` `getMostHated` is null for `isAlikeDead`; `Creature.decayMe` `Creature.java:2465` and `Attackable.onSpawn` `Attackable.java:1455` clear the list): `RemoveDeadNpc` clears `HateList`, so a corpse carries no hate into decay or respawn. `DamageBy` is kept because `Attackable.calculateRewards` splits the kill over the AggroInfo damage shares. Test: `DeathClearsAggroTests`; scenes `death-aggro-cleared`, `hate-clear-on-kill`.
- Clan help: once a second while fighting, idle same-clan mobs within clanHelpRange (minus ignoreNpcIds) join on the same target.
- Net `AutoAttackStart` 0x0353 / `AutoAttackStop` 0x0354 (entity id): players = 15 s combat window, NPCs = has a target. The client reuses the legacy AutoAttackStart/Stop world apply.
- Gaps: no LOS/geo check on aggro, no peace-zone or level-gap rules, no stance re-send to a watcher who comes into view mid-fight, V2 gets no stance packets, mob-vs-mob hate not modelled.

## Slice 9 — auto soulshot, spiritshots / blessed spiritshots
- Net `RequestAutoSoulShot` 0x0355 (item id, enable) → zone; `AutoSoulShot` 0x0356 (item id, on/off) → client, plus SysMsg 1433/1434.
- Enabling charges at once; every discharge (melee swing, physical skill, magic skill) recharges from auto stacks (Mobius rechargeShots). One auto stack per kind (soul vs spirit). An empty or short stack turns auto off.
- `items.json`: weapon `spiritshots`, shot items `spiritshot` / `blessedSpiritshot` (+ shotGrade). Spiritshot ×2, blessed ×4 M.Atk in magic damage (Mobius calcMagicDam); item_skill glow 2047/2061 (+D..S).
- Re-equipping a weapon clears its charges and recharges from auto.
- Client: right-click an item shortcut toggles auto; state is tracked in NetSession (no slot highlight yet).
- Gaps: spiritshot cast-time / MP effects, magic crit, D–S shot items absent from items.json, no auto-shot slot highlight, V2 has no auto request.

## Slice 10 — magic crit / magic failure (PvE)
- Player magic skills vs mobs now follow Mobius calcMagicDam (MagicFailures=True): mcrit rolled first (`calcMCrit`, rate ‰ = (int)(mCritRate fold · WIT bonus [armed only]) · 10, i.e. ~1% base without buffs); then `calcMagicSuccess` rate = 100 − round(1.3^(targetLvl − magicLvl)).
- Failed → second roll succeeds and level gap ≤ 9 → ½ damage + SysMsg 158 "Your attack has failed."; else 1 damage + SysMsg 139 "<mob> has resisted your <skill>.". Success + mcrit → ×3 (×2.5 PvP) · `MAGIC_CRIT_DMG` (`mCritPower`) + SysMsg 1280 "Magic Critical Hit!".
- `skill-combat.json` carries Mobius per-level `magicLevel` for all 375 combat skills (`scripts/gen_skill_magic_levels.py`); missing table still falls back to attacker level.
- Buff/passive `mCritRate` / `mCritPower` fold through `CombatStat.MCritRate` / `MagicCritDmg` (Wild Magic 1303, item Wild Magic, Valakas necklace…).
- Gaps: no MAGIC_SUCCESS_RES / attribute bonus; no magic shield block; Drain 50% message variant; mobs casting at players not rolled; Fineage keeps the simplified WIT·10 ‰ base (Mobius `FuncMAtkCritical` also ·10 inside the calculator before the final ·10 — not ported).

## Slice 11 — hitConditionBonus (position / height)
- Mobius calcHitMiss: chance = (80 + 2·(acc − eva))·10, `chance *= HitConditionBonusData` (Java int truncation), clamp 200..980. Applies to player→mob and mob→player melee.
- Bonus = (100 + high +3 if attacker Δz > 50 / low −3 if < −50 + back +10 / front 0 / side +5) / 100 (hitConditionBonus.xml).
- Back/front use Mobius isBehind / isInFrontOf (60° cone vs target heading). Entity heading is now live: set from the move direction each movement tick and turned to the target on every swing (doAttack), so a mob fighting you faces you (front), while one walking away is hit from behind.
- Gaps: no game clock yet → night −10% not applied (wired as a parameter); rain unsupported in Mobius too; back/side crit bonuses (blow/critical position mods) and skill hit position not applied; V2/Net heading not re-broadcast from these server-side turns.

## Slice 12 — mob aggro / attack line of sight
- Port of Mobius `GeoEngine.canSeeTarget`: 3D grid line (GridLineIterator3D) from the higher end; per cell LOS Z = nearest layer if NSWE passable (anti-corner-cut) else next higher layer; blocked when above eye line + 48 (first 2 cells: start Z + 48); diagonal steps check both orthogonal neighbours; no-geo cells see-through. Closed doors between also block (DoorData.checkIfDoorsBetween).
- Aggressive mobs only take aggro on a player they can see (isAggressiveTowards). In thinkAttack a mob without LOS to its most hated target keeps moving to it instead of swinging.
- Peace zone: Mobius default `AltMobAgroInPeaceZone = True` (and the rule needs PEACE + NO_PVP), so mobs may aggro in towns — no change needed. Level-gap aggro: Mobius Interlude has none in isAggressiveTowards — no change.
- Gaps: no fences; silent move / fake-death / GM no-aggro not modelled; LOS not applied to player attacks/casts yet (Mobius: "Cannot see target"); getNearestZ >1000 lower-layer rule skipped.

## Slice 13 — blow skills (FatalBlow / Backstab / Lethal)
- **Citation base.** `Formulas.java:<line>` numbers mean the datapack pin `PINNED_MOBIUS_COMMIT`
  (`tools/import_npc_templates.py`, `e4b90cdf`), where the file sits at
  `java/org/l2jmobius/gameserver/mechanics/stats/Formulas.java`: `calcBlowDamage` `:521`, `calcBackstabDamage` `:594`,
  `calcCrit(attacker, target, skill)` `:1035`, `calcBlowSuccess` `:1740`.
  The gitignored `ref/mobius-ct0-interlude/` checkout is a **different, older revision** (`model/stats/Formulas.java`) —
  same method names, `:497` / `:568` / `:1005` / `:1707`, and it is not a pure offset: its `calcBlowDamage` carries a
  level-gap `penaltyMod` (`NPC_SKILL_DMG_PENALTY`) that the pin dropped, while the pin adds `ClassBalanceConfig`
  PvP/PvE blow/crit multipliers and gates the random spread on `RANDOMIZE_PHYSICAL_SKILL_DAMAGE` (default `true`).
  So a citation must name both method and pin line; a `ref/` line number is never a valid citation.
- `scripts/gen_skill_blows.py` adds Mobius blow data to `skill-combat.json` for player blows 16 Mortal Blow, 30 Backstab (new row), 263 Deadly Blow, 321 Blinding Blow, 344 Lethal Blow, 409 Critical Blow: `blowEffect`, `blowChance`, `fullLethal`/`halfLethal`, per-level `magicLevel`.
- calcBlowSuccess: Rnd(100) < blowChance · DEX bonus · (front 1 / side 1.5 / behind 2); Backstab also fails from the front. Failed blow = no damage (MP and shot still spent).
- calcBlowDamage: 77·(power + P.Atk·ss1.458)/P.Def · proximity (behind 1.2 / side 1.1 / front 1); Backstab: 77·(power + P.Atk)/P.Def · ss1.458 · proximity. Shield block/perfect, weapon random spread, skill crit (baseCritRate·10·STR ‰) ×2 + SysMsg 44.
- Lethal (after damage): skipped if magicLvl < mob level − 6, if `Creature.isLethalable` is false (`Formulas.java` `Lethal.java:60-68`) or for a raid/grand boss. `isLethalable` is NPC data, not a C# list: `scripts/gen_npc_lethalable.py` writes `lethalable` explicitly on **every** `data/npcs.json` row — `false` for the spawn ids an AI script clears in `onSpawn` (`NonLethalableNpcs.java:47`), `true` for the Mobius class default (`Creature.java:247`) — and the loader refuses a row without the flag, naming the NPC and `data/npcs.json` (`NpcCatalog.cs`). A spawn id an AI names but the template tree lacks fails the regen naming the id and the script. Rnd(1e6)/1e4 < full → HP 1 (SysMsg 1668), < full+half → HP ×0.5 ("Half-Kill!"). Each instant effect of a skill decides on its own `calcSuccess`, so the Lethal row rolls even when the blow did not land (`BlowSkillResult.Lethal`).
- #1254 unification: one blow path for any attacker/target pair. `ZoneWorld.ResolveBlow` folds player or NPC stats into `BlowSkillInput` (no pawn-kind branch inside the formula), `ZoneWorldBlow.RollBlow` is the single entry for the player cast path (`RollSkillDamageCore`) and the NPC AI cast path (`RollNpcSkillDamage`). `BlowNumbers` is the one selector of a pawn's stat source: it carries P.Atk/P.Def/STR/DEX/crit/shield/weapon and the pawn's own `CombatStatMods`, so `AttackerStatMods` / `TargetStatMods` (a second `Kind == Player` branch) are gone. Mobius parity added: `PVP_PHYS_SKILL_DMG` / `PVP_PHYS_SKILL_DEF` (calcBlowDamage/calcBackstabDamage `isPvP` block, `Formulas.java:521` / `:594`), target `DEFENCE_CRITICAL_DAMAGE`(`_ADD`) in the damage product, target `DEFENCE_CRITICAL_RATE`(`_ADD`) in `calcCrit` (`Formulas.java:1035`), NPC `stats str` for the skill crit rate, and the Lethal CP/HP write travelling beside the damage (`SkillDamageMessage.Lethal`) so a PvP victim is updated at the barrier, not read from the caster.
- Dispatch: a skill with a `skill-combat.json` damage row goes to the attack handler even when its `<for>` block carries a derangement payload (`Lethal` on Backstab 30 / Deadly Blow 263 / Lethal Blow 344 / Blinding Blow 321 / Critical Blow 409 / Lethal Shot 343, `TargetCancel` on Stunning Shot 101 / Shock Blast 361 / Earthquake 347 / Aura Flash 1417, `Fear` on Sword Symphony 98). Those payloads run on the same hit, next to the damage (Mobius `Skill.applyEffectScope` builds one effect list per skill). The Lethal row itself is owned by exactly one path per skill, and no caller decides which: `RunInstantPayloadEffects` drops a `Lethal` row when `skill-combat.json` has a damage row for the skill (that row is what `RollSkillDamage` / `RollBlow` already rolled beside the damage) and applies it when Lethal is the skill's only payload (Banish Undead 405, Banish Seraph 450, Turn Undead 1400).
- Fail-loud: a `kind=blow` catalog row without `blowEffect`, `blowChance` or a positive per-level `power` refuses the load with `RequiredDataException` naming the skill and `skill-combat.json` (`SkillCombatCatalog.Validate`).
- Gaps: BLOW_RATE / P_SKILL_EVASION stat mods are read but the catalog still ships no source rows for them, attribute (element) bonus, NPC skill enchant routes, Mortal Blow MP/reuse in the existing catalog row differ from Mobius XML (kept untouched).

## Slice 14 — player LOS on attack / cast; level-gap damage
- Player melee swing (doAttack) and attack-skill cast (doCast) check the Slice 12 `canSeeTarget` port (geo + closed doors). No LOS → SysMsg 181 "Cannot see target.", attack intention and approach cleared, no swing / no MP or reuse spent. Covers auto-attack ticks and casts fired on arrival.
- Level-gap damage penalty: Mobius CT_0 Interlude `Formulas` has none for physical/magic damage vs mobs (level gap only enters magic failure and Lethal's magicLvl gate, both modelled, plus debuff land rate, not modelled yet) — nothing to port.
- Gaps: buffs/support skills don't check LOS.
- Approach pathfinding (#273): `ApproachTarget` → `StartTimedMove` uses MoveCheck + `FindPath`; ETA follows remaining path length; sticky repaths when stopped short of reach; approach sync tracks the current geo leg.

## Slice 15 — skill weapon conditions
- `scripts/gen_skill_conditions.py` copies plain Mobius `<conditions><using kind=".."/></conditions>` into `skill-combat.json` `usingKinds` (41 skills: DAGGER blows, BOW, DUALFIST, SWORD/BLUNT Power Strike…; 10 compound and/or/not conditions skipped).
- Attack-skill use checks them with the passive-mastery `Wearing` rules (ConditionUsingItemType); mismatch → SysMsg 113 "<skill> cannot be used due to unsuitable terms.", no cast / MP / reuse.
- Weapon + race vulnerabilities (`calcAttackTraitBonus`): done — `scripts/gen_npc_weapon_traits.py` folds NPC skillList `DefenceTrait` passives (weapon + type-2 weakness) into `npcs.json` `defenceTraits`; melee / phys skill / blow multiply by `ZoneCombat.AttackTraitBonus` (weapon × Detect Weakness AttackTrait product).
- Gaps: compound conditions, buff/debuff skill conditions, NPC soulshots.

## Slice 16 — cast ↔ movement (Mobius CreatureAI.thinkCast / PlayerAI / Player.useMagic)
- Bug: casting while running kept the Net timed move (server and client) — you could run and cast. Root cause: the cast path never called `StopTimedMove`, and range was measured from a stale (un-advanced) position.
- Now: every cast (attack / buff / debuff / support) advances the pawn, stops the run (`clientStopMoving`), faces the target and sends watchers a zero-length MoveState; the client stops its click-to-move on MagicSkillUse (`PlayerWorldApply`).
- Move order mid-cast (Net): saved as next intention (`session.QueuedMove`), runs when the cast ends (V2 keeps the old "casting" refuse).
- Skill used mid-cast: queued (`setQueuedSkill`) via PendingCast, fires at `CastingUntilMs`.
- Buff/debuff/support now hold `CastingUntilMs = hitTime` too (move/skill queue and sit block apply); their effect is still instant at cast start (Mobius applies at hitTime) — open.
- Attack mid-cast: already waits and swings after the cast (auto-attack tick). Sit mid-cast → refused; sit while running → sits on arrival (RequestActionUse NextAction EVT_ARRIVED).
- Open: no cast interruption by damage/stun (Interlude has no move-cancels-cast — the client simply can't move); MagicSkillCanceled on target death/out of range; channeling skills; sit blocked by combat stance (stricter than Mobius sitDown); teleport/gatekeeper doesn't clear queued cast/move; buff hitTime-delayed effect.

## Still open (PvE priority)
1. ~~Physical-skill crit/evasion stat mods (CRITICAL_DAMAGE, BLOW_RATE, P_SKILL_EVASION)~~ — done.
2. ~~Night game clock (GameTimeTaskManager) for the −10% dark bonus~~ — done (`ZoneGameTime`, HitConditionBonus night).
3. ~~magicLvl in skill-combat.json + mcrit stat mods~~ — done (slice 10 follow-up).
4. ~~NPC soulshots~~ — melee stock+chance (`gen_npc_shots.py`); ~~spiritshots on NPC magic~~ (`NpcRechargeShots` / `DischargeAndRechargeNpcSkillShots`); ~~SS/SPS glow `MagicSkillUse` on proc~~ (`FanoutNpcShotGlow`); raid boss materialize shot stock still open.
5. ~~Weapon vulnerabilities (NPC passive traits)~~ — done (#261).
6. ~~NPC blow/magic skills on players (#259)~~ — attack via `gen_npc_ai_skills.py`; HEAL/BUFF/DEBUFF/IMMOBILIZE/silence + clan heal + SUICIDE via `gen_npc_ai_support.py`. Sleep/stun/paralyze block move+skills; root blocks move; silence blocks skills. Suicide = HP&lt;30% + skill chance + aura MagicalAttack then self-die. RES N/A on Interlude NPC skillLists.
7. **Pets / summons** — next large combat feature (matrix #17).

## Slice — NPC soulshots (Mobius `Npc.rechargeShots`)

- `npcs.json` carries `soulShot` / `soulShotChance` / `spiritShot` / `spiritShotChance` from Mobius `<param name="SoulShot|…">` (~1355 templates).
- NPC shot cycle (Mobius `Npc.rechargeShots`, `Creature.doAttack` / `onHitTimer` / `onMagicHitTimer`): `NpcRechargeShots` rolls `Rnd(100) > chance` against stock at hit time (hit or miss) and at the end of each NPC skill, setting `NpcSoulshotCharged` / `NpcSpiritshotCharged`; a melee swing uses the charge and spends it only if the hit lands (a miss keeps it); a skill spends its shot kind whether it hits or not.
- `FanoutNpcShotGlow` (`ZoneWorldShots.cs`) broadcasts grade soulshot/spiritshot item skills (2039 / 2150–2154 / 2047 / 2155–2159) to `NetWatchersOf(npc)` when `NpcRechargeShots` proc succeeds.
- Gaps: raid boss materialize path does not copy shot stock from template. Pinned `ref/acis-382-stable/` has no `Npc.java` / `Creature.java` to verify an “already charged” skip on `Npc.rechargeShots`.

## Slice — CRITICAL_DAMAGE / BLOW_RATE / P_SKILL_EVASION + IG night

- `CombatStat.CritDmg` / `BlowRate` / `PSkillEvasion` from Mobius `critDmg` / `blowRate` / `pSkillEvas` (buff + passive catalogs regenerated).
- Melee crit and blow skill-crit damage · `CRITICAL_DAMAGE`; blow success folds `BLOW_RATE` over chance·DEX·side.
- Physical attack skills (incl. blows): `calcPhysicalSkillEvasion` before damage; non-blow skills with `baseCritRate` roll STR crit ·2 · CritDmg (Mobius `PhysicalAttack`).
- `ZoneGameTime`: 6 IG days / real day, night while IG hour &lt; 6; wired into `HitConditionBonus(..., night: IsNight)`.

## Spoil / Sweeper (Mobius CT0 parity)

Rules in `data/spoil.json` + `Fineage.Game.Services.SpoilRules`; applied by `ZoneWorldSpoil.cs` through the normal `SkillUse` path.

| Step | Mobius | Fineage |
|---|---|---|
| Spoil 254 | `Spoil` effect: alive monster (109), not spoiled (357), `calcMagicSuccess` with skill magicLevel table 10…72 (resist 139), set spoiler, SysMsg 612, EVT_ATTACKED | Same; hate added to spoiler. Resisted cast still costs MP/reuse; 357/109 cost nothing. Applied at cast start (not after the 1.8 s hitTime). |
| Death | `RollCorpse` spoil list separate from droplist | Unchanged: `data/drops` corpse entries rolled only when spoiled |
| Corpse time | DefaultCorpseTime 7 s + SpoiledCorpseExtendTime 10 s when spoiled | Same (17 s). **Fixed:** spoiled corpses no longer wait forever; unswept spoil decays with the corpse. |
| Sweeper 42 | `ConditionPlayerCanSweep`: spoiled (343), spoiler or looter party (683), not old corpse — ≥2 s before decay (1247), slots/weight | Same; bag full 195 / weight 196 |
| Festive Sweeper 444 | `TARGET_AREA_CORPSE_MOB` + `SWEEP`: same sweep gates per corpse in `skillRadius` 200 around the selected corpse primary; one `mpConsume` | `CorpseAffectTargets` + `ApplySweep` at hitTime; datapack `affectRange` 200, `mpConsume` 12 (aCis `0400-0499.xml`) |
| Spoil Festival 302 | AREA spoil on living attackables in affect range | Wired (`HostileAffectTargets` + `ApplySpoil`) |
| Loot | `takeSweep` → sweeper (party: `distributeItem`) + ConsumeBody | Done (#260): FINDERS_KEEPERS / RANDOM* / BY_TURN* via `PartyLootRules`; spoil respects *INCLUDING_SPOIL; adena split in range. Ground pickup uses the same rules with `spoil=false`. |

Stubs: spoil success ignores Mobius MEN/level-bonus extras (base `calcMagicSuccess` only). Admin hooks (opcodes 30/31, `FINEAGE_ZONE_ADMIN`) reuse the same core (admin spoil skips the roll and hate).

## Herbs (auto-use on pickup)

Data: `data/herbs.json` (`HerbCatalog`), from Mobius CT0 items 8600–8614 / 8952–8953 (`immediate_effect`, `ItemSkills`) and skills 2278–2285. Handler: `ZoneWorldHerbs.cs`, hooked in `TryPickup` after the drop-protection / range / dead checks.

- Mobius `Player.doPickupItem`: a herb is used on the picker and destroyed — never enters the inventory, no "You have obtained" message.
- Herb of Life 2278 (15/25/100 % HP), Herb of Mana 2279 (11/18/100 % MP): HealPercent capped at max, SysMsg 1066 / 1068, StatusUpdate fan-out. A full-HP player still consumes it (Mobius has no refusal); dead players can't pick up.
- Buff herbs 2280 P.Atk ×1.15, 2281 M.Atk ×1.75, 2282 Atk.Spd ×1.33, 2283 Cast.Spd ×1.3, 2284 Crit ×1.3, 2285 Speed +33 — 300 s abnormals via the shared `CastBuff` path; Warrior 8612 = 2280+2282+2284, Mystic 8613 = 2281+2283, Recovery 8614 = 100 % HP+MP.
- 60 s ground lifetime (HerbAutoDestroyTime) now uses the same catalog (8954 Blue Primeval Crystal is no longer treated as a herb).
- Drops: 20 Elven Starting monsters (e.g. 20336 Green Dryad, 20019 Dryad Elder, 20468–20472 Kaboo orcs, 20534 Red Keltir) carry herb groups in `data/drops`; Elven Village itself has none.
- Stubs: same-abnormalType replacement (e.g. Herb of Power vs Might) follows the existing per-skill abnormal list, not Mobius abnormalType groups. A herb stack with count > 1 applies once per pickup.

## Cast interrupt / cancel at launch

Rules: `Fineage.Game.Combat.CastRules`; Zone: `ZoneWorldCastInterrupt.cs` + `ResolvePendingHit`.

- **Break on hit** (Mobius `Formulas.calcAtkBreak`, `AltGameCancelByHit=Cast`): a player hit by a mob melee swing while a **magic** attack skill is in flight rolls `15 + √(13·dmg) − (MEN bonus·100 − 100)`, clamped 1–99 %. On break: no hit, casting window cleared, queued cast dropped, SysMsg 27 "Your casting has been interrupted.". Physical skills (Power Strike…) are never broken (`breakCast` is magic/static only).
- **Abort at launch** (`onMagicLaunchedTimer`): at hitTime the target must still exist and be alive, be within the skill's **effectRange** (now in `skill-combat.json`, 314 skills via `scripts/gen_skill_effect_range.py`; castRange fallback) and be in line of sight. Otherwise the cast aborts silently: no damage, `mpConsume` not spent (only `mpInitialConsume` was), reuse stays.
- **Teleport** (`Relocate`, used by gatekeepers / dungeons / travel token): aborts the cast and clears queued cast, pickup, auto-attack and approach (Mobius `teleToLocation`).
- Zone emits `MagicSkillCanceled` `0x03AD` to caster + watchers on every `AbortCast` (hit-break, target gone, teleport…). The Unity client still needs a decoder/handler for the cast bar (#807).
- Stubs / deferred: stun/sleep/paralyze interrupts via control abnormals (`AbortCast` is the hook; NPC immobilize/silence landed in #259), legacy non-`skill-combat` attack skills aren't interruptible, full channeling, magicLvl/land-rate polish, buffs on magic crit.

## Buff / debuff / heal / Spoil at hitTime

Mobius `Creature.doCast` → `onMagicLaunchedTimer` → `onMagicHitTimer` → `callSkill`: effects land when the cast completes. Fineage now does the same for player casts of buffs, debuffs, heals/support and Spoil (`ScheduleEffect` / `ResolveDeferredEffect` in `ZoneWorldCastInterrupt.cs`).

- At cast start: target/range checks, `mpInitialConsume` + reuse, MagicSkillUse fan-out, casting window. Spoil's free pre-checks (109 invalid, 357 already spoiled) stay at start.
- At hitTime: the same launch checks as attack skills — target still alive (player target for friendly skills, NPC for bad ones), within escape range (`effectRange`, else `castRange`; self casts skip range/LoS) and in sight — then launch `mpConsume` (plus active song/dance surcharge on dances only), optional `hpConsume`, then the effect. Short MP at hit: SysMsg 24, `abortCast`, no effect and no HP cost. Item/free casts skip launch MP (`ChargeLaunchMp` false).
- Interrupts: `skills.json` now carries Mobius `isMagic` as `magicType` (0 physical, 1 magic, 2 static) and `effectRange` (`scripts/gen_skill_cast_meta.py`, 366 / 264 of 622 skills). `breakCast` only interrupts magic/static casts, so Shield/Might/Heal/curses can be broken by a mob hit (SysMsg 27, effect lost) while Spoil (physical) cannot.
- At hitTime (0.5 s): Sweeper 42 and Festive Sweeper 444 (loot via `ApplySweep` / area sweep). Still immediate: NPC-cast newbie buffs / blessing, herbs, playtest abnormals.
- Deferred: full channeling model, magicLvl/land-rate polish, buffs on magic crit, client cast-bar cancel packet.
## Movement speed (Mobius `Stat.MOVE_SPEED` / `runSpd`)

Mobius has **one** speed stat: `Stat.MOVE_SPEED("runSpd")` (`Stat.java:99`). Every speed getter folds that same calculator
onto a different base, so a Wind Walk really changes run, walk and swim speed alike:

| Java | Base | Notes |
|------|------|-------|
| `CreatureStat.java:426-434` `getRunSpeed()` | `baseRunSpd` (or the fast-swim base in water) | `baseRunSpd <= 0` → 0, no stat fold |
| `CreatureStat.java:439-447` `getWalkSpeed()` | `baseWalkSpd` (or slow-swim in water) | same `MOVE_SPEED` calculator |
| `CreatureStat.java:452-460` `getSwimRunSpeed()` | `baseMoveSpd/fastSwim` | player templates: 50 |
| `CreatureStat.java:465-473` `getSwimWalkSpeed()` | `baseMoveSpd/slowSwim` | player templates: 50 |
| `CreatureStat.java:487-495` `getMoveSpeed()` | swim pair in water else run/walk, by `isRunning()` | read every tick by `MovementTaskManager` |
| `PlayerStat.java:512-565` | — | `+ Config.RUN_SPD_BOOST`, then `MaxRunSpeed`, then mount penalties |

Evaluation order inside `calcStat(Stat.MOVE_SPEED, base)`:

1. **`FuncMoveSpeed`** (order 1) multiplies the base by `BaseStat.DEX.calcBonus(effector)` — `FuncMoveSpeed.java:34-45`,
   registered for **players and summons only** (`Formulas.java:220,248` on the pin). An NPC's calculator set gets a
   `MOVE_SPEED` entry only inside `if (!NpcConfig.NPC_SPEEDS_WITHOUT_STAT_BONUS)` (`Formulas.java:159-165`), and that flag
   defaults to `true` (`NpcConfig.java` `config.getBoolean("NpcSpeedsWithoutStatBonus", true)`), so by default NPC bases
   are never DEX-scaled. Fineage follows the default; enabling the flag would need real NPC MOVE_SPEED funcs first.
2. XML stat funcs by `order` (`StatFunction.java:24-31`): `SET` 0 → `DIV`/`MUL` 20 → `ADD`/`SUB` 30.
3. Players only: `+ Config.RUN_SPD_BOOST` (`Config.java:1655`, `Character.ini RunSpeedBoost`, default **0**) then the
   `Config.MAX_RUN_SPEED` cap (`Config.java:1765`, `Character.ini MaxRunSpeed`, default **250**).

There is **no lower clamp**: `MOVE_SPEED` is absent from the `calcStat` "never ≤ 0" switch (`CreatureStat.java:99-125`),
so 0 is a legal speed — which is exactly what Weight Penalty level 4 produces.

Fineage ports this as:

- `data/skill-stat-effects.json` (`scripts/sync_acis_skill_stat_funcs.py --include-stat-effects`) and `data/skill-passives.json`
  (`scripts/sync_acis_skill_stat_funcs.py`, `using` / condition gates kept) carry the `runSpd` stat — 140 non-passive skills (Wind Walk 1204
  +20/+33, Slow 1160 ×0.7, Berserker Spirit 1062 +5/+8, Paralyze 4164 ×0.5, Herb of Speed 2285 +33, Super Haste 7029 ×5…) and
  13 passives (Quick Step 169 +7/+11, Agile Movement 319 +5/+10 LIGHT-only, Clan March 389, Elven Mithril/Blue Wolf/Doom
  Robe/Dark Crystal/Major Arcana set +7, Grade/Weight/Death Penalty ×…). Scalars are expanded per skill level so a
  single-value function applies at every level.
- `ZoneEntity` keeps the template bases (`BaseRunSpeed`, `BaseWalkSpeed`, `BaseSwimRunSpeed`, `BaseSwimWalkSpeed` — the last
  two default to the run/walk base exactly like `CreatureTemplate.java:145-148`) apart from the cached live values
  (`RunSpeed`, `WalkSpeed`, `SwimRunSpeed`, `SwimWalkSpeed`).
- `ZoneWorld.FoldSpeed` runs one `MOVE_SPEED` evaluation: `dexBonus × base` (players) → set → mul → add/sub →
  `+ ZoneSpeedSettings.RunSpeedBoost` (players) → `MaxRunSpeed` cap (players only, so Valakas keeps 300). No floor.
- `ZoneSpeedSettings` exposes the ini knob as `FINEAGE_RUN_SPEED_BOOST` (default 0, negative/unparsable → 0).
- `ZoneWorld.MoveSpeedOf` is Mobius `getMoveSpeed()`: swim run/walk in water by `Running`, else run/walk. The old hardcoded
  `50` for swimmers is gone — swim speed now carries buffs, DEX and penalties.
- Recomputed (and ChangeMoveType fanned out to self + watchers when either gait moved) on: every abnormal change
  (`FanoutAbnormal`), `RefreshKnownSkills` (passives after enter / trainer learn / class transfer), gear equip-unequip
  (`PublishGear`), class change, death (`Abnormals.Clear()`) and water enter/exit. Mid-run the next movement tick already
  uses the new speed — no re-path needed. `ChangeMoveType` carries both speeds, so the client animates walk speed too.
- Wire values are the folded stat (Mobius `UserInfo.java:52-53` rounds `getRunSpeed()/getWalkSpeed()`), which is why
  enter-world UserInfo for Human Fighter now shows 126.5 / 88 instead of the raw template 115 / 80.
- Tests: `ZoneRunSpeedTests` — catalog has runSpd; `FuncMoveSpeed` DEX multiplier on run+walk; Wind Walk raises **both**
  gaits and the ChangeMoveType packet carries both; Slow ×0.7 on run/walk/swim; swim run ≠ swim walk and buffed in water;
  no lower floor (0 is legal, tiny multiplier is not clamped to 1); player 250 cap vs NPC 300 uncapped and not DEX-scaled;
  `RunSpeedBoost` as a flat `+N` before the cap; `FINEAGE_RUN_SPEED_BOOST` parsing; and a 1 s travel check that the buffed
  pawn covers more ground.
- **Weight Penalty 4270 — done** (`Player.java:1970-2015`). See slice 9 below; the absent lower clamp is exactly what
  makes level 4 correct (`runSpd ×0` → 0 stays 0).
- Also open: `Grade Penalty` 4267 is in the catalog but no player has it as a known skill (the grade-penalty slice still
  uses its own `GradePenalty` numbers); `Herb of Speed` abnormalType replacement is still per-skill; V2 clients only get the
  gait flag (`ChangeMoveTypeMsg` has no speeds — the client keeps its own run speed).

## Slice 9 — inventory weight and Weight Penalty 4270

Reference: `ref/mobius-ct0-interlude` — `model/actor/Player.java:1970-2015` (`refreshOverloaded`),
`model/actor/Creature.java:6278-6309` (`getMaxLoad` / `getBonusWeightPenalty` / `getCurrentLoad`),
`data/stats/skills/04200-04299.xml:1329-1346` (skill 4270), `model/itemcontainer/PlayerInventory.java:749-753`
(`refreshWeight` → `_owner.refreshOverloaded()`), `network/clientpackets/EnterWorld.java:208`,
`network/GameClient.java:493`, `network/serverpackets/EtcStatusUpdate.java:32-45`.

### Formula

```
maxLoad      = floor(Stat.CON.calcBonus(creature) * 69000 * Config.ALT_WEIGHT_LIMIT)
               then folded through calcStat(Stat.WEIGHT_LIMIT)          -- Creature.java:6284-6285
bonusPenalty = calcStat(Stat.WEIGHT_PENALTY, 1)                          -- Creature.java:6294
load         = inventory.getTotalWeight()                                -- Creature.java:6306
weightproc   = (load - bonusPenalty) * 1000 / maxLoad                    -- Java int division, truncates
```

| `weightproc` | level | skill 4270 `regHp`/`regMp` | skill 4270 `runSpd` |
|---|---|---|---|
| `< 500` | 0 (no skill) | — | — |
| `500..665` | 1 | ×0.5 | ×1.0 |
| `666..799` | 2 | ×0.5 | ×0.5 |
| `800..999` | 3 | ×0.5 | ×0.5 |
| `>= 1000` | 4 | ×0.5 | ×0.0 |

`setOverloaded(load > maxLoad)` is a separate strict comparison (`Player.java:2004`), and `_dietMode` (admin
"ignore weight penalty", `Player.java:638`) forces level 0 — not modelled, there is no admin system yet.

### Fineage port

- `Fineage.Game.WeightPenalty` — pure maths: `BaseMaxLoad(conBonus, altWeightLimit)`, `Level(load, maxLoad, bonus)`,
  `WeightPercent`, `IsOverloaded`, `SkillId = 4270`, `MaxLevel = 4`. `WarehouseRules.MaxLoad` and `ShopTrade.MaxLoad`
  now delegate here instead of keeping their own `69000` literal, so shop/warehouse guards and the penalty share one limit.
- `ZoneWeightSettings` — `FINEAGE_ALT_WEIGHT_LIMIT` (`Character.ini AltWeightLimit`, `Config.java:1654`, default **1**).
  Parsed with the invariant culture, since the ini always uses a dot.
- `ZoneWorld.MaxLoadOf` = `Stat.WEIGHT_LIMIT` folded over the CON base, so Weight Limit 150 (×2/×3/×4), Quiver of Holding
  418 and the robe-set enchants (×1.3) all move the limit through the normal passive pipeline.
  `ZoneWorld.BonusWeightPenaltyOf` = `Stat.WEIGHT_PENALTY` with default 1 (armor sets 3512/3521/3531/3539/3555/3556 add
  +5759…+5795). `ZoneWorld.CurrentLoadOf` = `Inventory.TotalWeight`.
- **Skill 4270 is folded as a virtual passive source**, not written into `ZoneEntity.KnownSkills`: that dictionary is the
  persisted skill book and `RefreshKnownSkills` rebuilds it from the skill tree on every class change / trainer purchase,
  which would silently drop the injected level. `ZoneWorld.FoldWeightPenalty` applies the same funcs from
  `data/skill-passives.json` into the same `CombatStatMods`, so 4270 composes with buffs, masteries and the DEX factor in
  one `MOVE_SPEED` evaluation (mul 20 then add 30 — Wind Walk's `+20` lands *after* the ×0.5).
- **Recompute points.** Mobius funnels every add/remove/equip/trade through `PlayerInventory.refreshWeight()`
  (`PlayerInventory.java:749-753`); every Fineage inventory write funnels through `ZoneWorld.SaveInventory`, so
  `RefreshWeightPenaltyAfterInventoryChange` lives there: pickup, drop, shop buy/sell, private trade (both sides),
  warehouse deposit/withdraw, enchant, equip/unequip, quest reward, sweep, shot consumption, olympiad grant.
  The one add path that never calls `SaveInventory` is `GrantItemRequest` (the bag is persisted on leave), so
  `TryGrantItem` calls the recompute explicitly — otherwise an authoritative grant across 50 % left the pawn
  unpenalised. `TryEnterAsync` also recomputes after `RefreshKnownSkills` (so Weight Limit / armor-set passives are
  already in `KnownSkills` when the limit and bonus are read) — that is Mobius `EnterWorld.java:208` /
  `GameClient.java:493` running `refreshOverloaded()` before the first `UserInfo`. Nothing is persisted: the level is a
  function of the bag.
- **Level change** → `RefreshRunSpeedAndFanout` (recompute, then `ChangeMoveType` to self + knownlist when a gait moved)
  and `FanoutEtcStatusUpdate` (self only, `Player.java:2011-2012`). Level 1 keeps `runSpd ×1.0`, so it legitimately sends
  no `ChangeMoveType` — only `EtcStatusUpdate`. Levels 4 → 0 free the pawn again.
- **Client packet** `EtcStatusUpdate` (`0x035D`, `NetOpcode`/`NetCodec`/`EtcStatusUpdateNetMsg`): Mobius field order
  (`EtcStatusUpdate.java:39-45`) — entity, charges, weight penalty 0–4, chat-blocked, danger-area, grade-penalty *flag*,
  charm-of-courage, death-penalty. Sent on enter (`NetZoneServer` ahead of `UserInfo`) and on every level change. Fields
  Fineage does not model yet (force charges, chat ban, danger area, charm of courage, death penalty) go out as 0, exactly
  like a clean Mobius character.
- **Regen** — `TickRegen` folds `CombatStat.RegHp`/`RegMp` through `PlayerStatMods`, so 4270 halves the rate. Fineage keeps
  vitals as ints where Mobius keeps doubles, so the fractional remainder is carried per entity (`RegenCarryHp/RegenCarryMp`):
  a halved 1 HP/tick pays out 1 HP every second tick instead of being floored to 0 forever, and a leftover carry is not
  discarded when the penalty clears.
- **Config note:** `AltWeightLimit` is the only weight knob in `Character.ini`; the `Player.ini` slot caps
  (80/100 inventory, 100/120 warehouse) are honoured by `WarehouseRules`/`ShopTrade` and are independent of the load.
- Tests: `WeightPenaltyTests` (48) — thresholds 499→0 / 500→1 / 665→1 / 666→2 / 799→2 / 800→3 / 999→3 / 1000→4, Java
  truncation, bonus subtraction, `maxLoad <= 0`, `IsOverloaded` strictness, CON×69000×AltWeightLimit,
  `FINEAGE_ALT_WEIGHT_LIMIT` parsing; catalog carries the 4270 funcs; speeds ×1/×0.5/×0.5/×0 and regen ×0.5 at every level;
  composition with Wind Walk; NPCs never penalised; live `ZoneWorld` — enter, relog, level-1 vs level-2 fanout shapes,
  recovery, level 4 stops the pawn, give/drop/grant through the bag hooks, `MaxLoadOf` folding 150, `BonusWeightPenaltyOf`
  folding 3512, `EtcStatusUpdate` projection + codec roundtrip, and regen halving with carry.
- **Observation worth knowing:** the official Interlude starter kit (`stats/players/initialEquipment.xml`: Squire's
  Sword, Dagger, Squire's Shirt/Pants, Tutorial Guide) weighs 7821 against an 88320 elven-fighter limit — about **9%**,
  so a brand-new character is at weight-penalty level 0. The previous custom pack (5000 soulshots, potions, Dice
  (Clover)) is no longer granted on create.
- Still open here: pets (Mobius `Pet.refreshOverloaded`, `Pet.java:1205`) — no summon/pet inventory yet; `_dietMode`;
  `EtcStatusUpdate` charges/danger-area/charm/death-penalty stay 0 until those systems exist.

## Slice — world region activation / 90 s AI lease (#1106)

Source: `ref/mobius-ct0-interlude/java/org/l2jmobius/gameserver/model/WorldRegion.java`,
`Config.java:2053`, `dist/game/config/General.ini`.

- Mobius regions are 2048 units (`World.SHIFT_BY = 11`). `addVisibleObject` calls `startActivation` for the first
  playable: the region itself goes active at once, and a `1000 * Config.GRID_NEIGHBOR_TURNON_TIME` (1 s) timer turns
  the 1-ring on. `removeVisibleObject` calls `startDeactivation` when `areNeighborsEmpty()` — no playable anywhere in
  the 3×3 neighbourhood — and starts a `1000 * Config.GRID_NEIGHBOR_TURNOFF_TIME` timer
  (`General.ini GridNeighborTurnOffTime = 90`). Both write the same `_neighborsTask`, so `startActivation` cancels a
  pending deactivation on the way back in.
- Fineage already had the 2048-unit microregions and the 1 s neighbour grace; it retired a region on the first tick
  that saw the neighbourhood empty, i.e. it had no turn-off timer at all. That is the divergence: a player who stepped
  out and back found a frozen mob instead of the state Mobius preserved for 90 s.
- Now `RegionDeactivationGraceMs = 90_000` and `_regionLeftAtMs` hold the per-region lease. A region that stops being
  desired keeps its AI until the lease runs out; becoming desired again removes the entry (Mobius
  `_neighborsTask.cancel(true)`). Only the expiring regions run `OnRegionDeactivated`.
- `ZoneWorldRegionActivation.SleepNpc` (`switchAI(false)`, `WorldRegion.java:58-109`) runs per attackable and without
  a fight gate — the region
  is retired because no playable is left, so a held target is out of reach by construction: `setTarget(null)`,
  `clearAggroList()` (`Attackable.java:1141`: list plus overhit state), `getAttackByList().clear()`, `stopMove(null)`,
  `stopAllEffects()`, `getAI().setIntention(IDLE)` + `stopAITask()`, `abortAttack()`, and `teleToLocation(spawn)`
  when `calculateDistance2D(spawn) > Config.MAX_DRIFT_RANGE` (`NPC.ini MaxDriftRange = 300`). HP and the spawn row are
  untouched, so the pawn returns with the state the lease preserved.
- Walking-route NPCs and boats are excluded: Mobius moves them from `WalkingManager` / `BoatManager`, which
  `switchAI(false)` does not stop.
- Tests: `ZoneRegionDeactivationHysteresisTests` (lease keeps AI at +30 s and +89.999 s, expiry at +90 s runs the full
  `switchAI(false)` state wipe, re-entry at +60 s cancels the timer for good, drift past `MaxDriftRange` snaps home,
  a target held without a watcher is dropped) and the existing `ZoneMicroRegionActivationTests` (1 s neighbour grace,
  1-ring ring, per-instance independence). AI reference scenes `activation-idle-leave-30s`,
  `activation-idle-leave-92s`, `activation-reentry-30s`, `activation-no-duplicate-reentry`,
  `activation-fighting-stays-awake`, `activation-returning-stays-awake` all pass with no declared divergence.

## Slice — CP-aware target damage (Mobius `PlayerStatus.reduceHp`)

Source: `ref/mobius-ct0-interlude/java/org/l2jmobius/gameserver/model/actor/status/PlayerStatus.java`

- CP (`reduceHp` 66-225, `reduceCp` 49, `doRegeneration` 391-410) is the first barrier for a player target when the
  credited attacker is playable (`attacker.isPlayable()`: player or summon) and the call did not set `ignoreCP`:
  CP absorbs the whole amount while it lasts, otherwise it drops to 0 and the remainder lands on HP. NPC attackers,
  missing attackers, HP consumption, healing, max-vital setup, death/respawn and admin writes never spend CP.
- Fineage now has one shared path: `TargetDamage.Split` (pure CP/HP split) and `ZoneWorld.ApplyTargetDamage` (vitals +
  actual `DamageSplit` return). Melee, player/NPC skill damage, reflect, summon damage, channel ticks, DOT ticks,
  environment damage zones, siege structures and `CpDamPercent`/`ReduceCp` all use it. `HpDrain` receives the actual
  HP loss, so a hit fully absorbed by CP does not heal the caster.
- Death/cast-break/reflect/absorb order is unchanged: reflect and absorb still use the rolled damage like
  `Creature.doAttack`; `MaybeBreakCast` still sees the rolled amount; a CP-only hit leaves HP untouched but can break a
  cast, exactly as `PlayerStatus.reduceHp` does.
- Duel bars now publish live CP and a normal duel end restores the pre-duel CP snapshot with HP/MP
  (`Duel.PlayerCondition.restoreCondition`); an interrupted duel does not restore.
- `Formulas.calcPhysDam` is implemented as `76 * damage * proximity / defence` (front 1 / side 1.1 / behind 1.2), matching
  CT0. The differential pilot `physical-attack-human-fighter-40` records that golden; a leftover P.Atk 42 vs 42.7248
  (inside the stat tolerance, still visible on `damageNoCrit`) is still open
  red finding for the next #979 slice; this slice did not change the physical constant.
- Differential pilot: `cp-reducehp-human-fighter-40` evaluates the source-verified CP branch (full absorb, overflow,
  NPC attacker bypass, explicit `ignoreCP`) in `MobiusFormulaDriver` and compares it with `TargetDamage.Split`.
  The golden is generated by `--refresh-oracle`, never hand-entered. Physical stats/rolls remain covered by the existing
  pilot; categories not represented in the harness stay unverified rather than being asserted.
- Tests: `TargetDamageSplitTests`, `TargetDamageWorldTests`, `DirectHpWriteGuardTests`, `ZoneCpRegen*`, duel tests,
  and the MobiusDiff CP/pilot tests. The source guard rejects new subtractive `CurHp` writes outside
  `ZoneWorldTargetDamage.cs` unless the line carries an explicit `hp-write: <reason>` marker.
- Incoming redirects now follow the CT0 order in `IncomingDamage.PlanPlayer` / `PlanSummon` and `ApplyTargetDamage`:
  Transfer Pain (`transDam`, skill 1262) to an in-range servitor within 900 world units strict 3D (`TransferPainRange`, aCis/L2Off PTS; party redirects stay 1000), servitors only (never pets, never fatal; self-damage and skill HP costs skip redirects), then Arcane Shield
  (`manaShield` add 70 on skill 1556: 30% of the remainder is paid as MP; if MP covers it the hit is fully absorbed
  and the party transfer is skipped; if not, the shield is removed and the leftover continues), then
  `TRANSFER_DAMAGE_TO_PLAYER` to `TransferDamageToObjectId` (party + range checks, `reduceCp` (which mutates the transferred amount when CP cannot cover it) then
  `reduceCurrentHp(share)` on the caster, same integer split as `PlayerStatus` / `SummonStatus`). Tests:
  `IncomingDamagePlanTests`, `IncomingDamageWorldTests`.
- DOT stores the effector object id and routes the CT0 five-argument `reduceCurrentHpByDOT` path with that
  attacker (playable → CP first, NPC/missing → HP); a persisted abnormal with no effector keeps the
  no-attacker bypass.
- **#979 closure (dev, formula + zone goldens):** 52 Java-traced differential scenarios under
  `tools/Fineage.MobiusDiff/scenarios/` (catalog guard: `Combat979GoldenCatalogTests`), unified
  `ApplyTargetDamage` + `DirectHpWriteGuardTests`, CP pilot `cp-reducehp-human-fighter-40`, PvP melee CP
  regression `NetPvpCpBarrierRegressionTests`, incoming redirects `IncomingDamage*Tests`, cast-break
  `CastInterruptTests` / `TargetDamagePipelineTests` / `DebuffApplyMatrixTests`, abnormal stack
  `ZoneAbnormalStackTests`, soulshot/auto-charge `ZoneAutoShotTests` + bow/SS cells in
  `PhysAutoMatrixTests`, buff stat fold via `physical-attack-human-fighter-40` (Might/Focus/Haste) and
  `AttrStatsMatrixTests` (enchant + passives). **Intentionally out of scope for #979:** full GameServer
  boot oracle (`fullServerVerified=false` in the harness), every CP-damage skill effect beyond
  `CpDamPercent`, Lethal DEATH-trait / attribute multipliers (see blow slice), and a complete Interlude
  buff/debuff cartesian (lifecycle is covered in zone tests, not a second differential matrix).

## Physical auto-attack differential matrix (#979)

Java-generated goldens under `tools/Fineage.MobiusDiff/scenarios/phys-auto-*.json`, asserted by
`tests/Fineage.MobiusDiff.Tests/PhysAutoMatrixTests.cs`. The oracle evaluates Mobius CT0
`Formulas.calcPhysDam` / `calcHitMiss` / `calcCrit` / `calcShldUse`,
`Creature.calculateTimeBetweenAttacks` (`(int)(500000 / getPAtkSpd())`) and
`calculateReuseTime` (bow default reuse 1500 → `(reuse * 333) / pAtkSpd`).
ClassBalanceConfig PvP/PvE multipliers are treated as 1.0 (Mobius-custom; Fineage has no
matching Interlude catalog). Distance-scaled bow damage is off in Mobius
(`DistanceBowDamage` default `false`) and is not applied. This checkout has no
`ref/.../dist/game/data/stats` XML, so the Java driver falls back to Fineage's
Mobius-transcribed JSON catalogs for inputs; the formulas themselves stay in the
independent Java evaluator.

Two production divergences found by the matrix were fixed in the same slice:

- Intermediate `(int)` truncation in `PlayerCombatFormulas.PhysicalAttack` /
  `PhysicalDefence` (Human Fighter 40 P.Atk 42 vs Mobius 42.7248, damage 71 vs 73).
  Combat now keeps the double through `calcPhysDam` (`PAtkPrecise` / `PDefPrecise`);
  UserInfo still sends the truncated int.
- Auto-attack interval used `500000 / (int)pAtkSpd` (Long Sword 1201 ms) instead of
  Mobius `(int)(500000 / getPAtkSpd())` with the double (1199 ms). `AttackTimeMs`
  and bow reuse now take the precise speed (`PAtkSpdPrecise`). Bows add
  `calculateReuseTime` on top of `timeAtk` (`PlayerAttackTimeMs`).

Attacker × target cells (and the weapon used when the attacker is a player):

| Cell | Scenario | Front dmg | Side | Back | SS | Crit | Hit ‰ (front) | Interval ms | Notes |
|------|---------------------|------|------|----|------|----------------|-------------|-------|
| player→mob sword | `phys-auto-p2m-sword` | 63 | 69 | 76 | 127 | 127 | 980 | 1199 | HF40 Long Sword vs Gremlin (lv 1) |
| player→mob blunt | `phys-auto-p2m-blunt` | 63 | 69 | 76 | 127 | 127 | 980 | 1199 | Bone Club (same pAtk/pAtkSpd as Long Sword) |
| player→mob dagger | `phys-auto-p2m-dagger` | 58 | 64 | 69 | 116 | 116 | 980 | 1049 | Crafted Dagger, pAtkSpd 433 |
| player→mob pole | `phys-auto-p2m-pole` | 63 | 69 | 76 | 127 | 127 | 980 | 1398 | Short Spear, range 80 |
| player→mob bow | `phys-auto-p2m-bow` | 60 | 66 | 73 | 121 | 121 | 980 | 3100 | range 500, reuse 1549, timeAtk 1551 |
| player→mob fist | `phys-auto-p2m-fist` | 76 | 84 | 92 | 153 | 153 | 980 | 1398 | Cestus (Interlude `WeaponType.Fist`) |
| player→mob dual | `phys-auto-p2m-dual` | 193 | 212 | 231 | 386 | 386 | 980 | 1398 | Saber*Saber (no no-grade dual) |
| player→mob 2h sword | `phys-auto-p2m-bigsword` | 55 | 61 | 66 | 111 | 111 | 980 | 1398 | Brandish; Interlude has no BigSword type |
| player→mob 2h blunt | `phys-auto-p2m-bigblunt` | 238 | 262 | 285 | 476 | 476 | 980 | 1398 | Atuba Hammer; Interlude has no BigBlunt type |
| player→player | `phys-auto-p2p-sword-shield` | 9 | 10 | 11 | 18 | 18 | 960 | 1199 | PvP=1, shield sDef 47 rate 22, CP 9 / HP 0 |
| mob→player | `phys-auto-m2p-gremlin` | 2 | 2 | 2 | 4 | 4 | 292 | 1976 | NPC not playable: CP bypass (HP 2) |
| summon→mob | `phys-auto-s2m-kat` | 88 | 97 | 106 | 176 | 176 | 980 | 1976 | Kat the Cat 14111 (catalog type Pet) |
| mob→summon | `phys-auto-m2s-gremlin-kat` | 6 | 7 | 8 | 13 | 13 | 475 | 1976 | no CP on the summon |
| player→summon | `phys-auto-p2s-sword-kat` | 30 | 33 | 36 | 60 | 60 | 980 | 1199 | Mobius `isPvP` (both playable), multipliers 1.0 |
| level-gap HF1→gremlin | `phys-auto-p2m-sword-lv1` | 44 | 48 | 53 | 88 | 88 | 782 | 1199 | accuracy uses level 1 |
| same-level HF40→alligator | `phys-auto-p2m-sword-alligator` | 18 | 19 | 21 | 36 | 36 | 782 | 1199 | Alligator 20135 lv 40 |

### Attribute / derived-stat goldens (slice 1)

Java-driver oracles for the nine Interlude base classes at level 40, Human Fighter / Human Mystic
at level 1, Human Fighter +4 enchant, and Human Fighter Weapon Mastery 141 L1 + Heavy Armor
Mastery 231 L1. Fighters wear Long Sword 2 + mithril 58/59/61/62; mystics wear Willow Staff 8 +
Tunic 426 / Stockings 462. Metrics: STR/DEX/CON/INT/WIT/MEN and bonus-table multipliers; P.Atk,
P.Def, P.Atk.Spd, M.Atk, M.Def, M.Atk.Spd; accuracy / evasion / crit ‰ / mCrit ‰; max HP/MP/CP.
Scenarios: `stats-*-40`, `stats-human-*-1`, `stats-human-fighter-40-enchant4`,
`stats-human-fighter-40-passives` (`AttrStatsMatrixTests`). M.Atk / M.Def / M.Atk.Spd stay as
untruncated doubles in the formula layer for **players** (same class of fix as P.Atk in the auto-attack matrix).
Do not mark a full matrix row in `docs/mobius-parity-matrix.md` from this slice; there is no
dedicated six-attribute row.

### Magic damage differential matrix (#979 slice 2)

Seven scenarios (`magic-*`, `MagicMatrixTests`) compare Fineage with a Java oracle that reads the Mobius
skill XML (`power`, `magicLevel`) and NPC XML (raw stats), folds NPC M.Atk / M.Def like `FuncMAtkMod` /
`FuncMDefMod`, and evaluates `calcMagicSuccess` + `calcMagicDam` + the `MagicalDamage` effect's `(int)` cast.
Cells: success rate, normal / spiritshot / blessed spiritshot damage, crit (NPC ×3, player→player ×2.5, with
`MAGIC_CRIT_DMG`), half-fail, resisted, shield block (`mDef += sDef`) and perfect block, random-damage
spread bounds. Casters: Human / Elven / Dark Mystic with Willow Staff, unarmed Human Mystic; targets: Gremlin,
Validus, Skeleton Royal Guard (shield), Basilisk, Ant Recruit, an HF40 player.

Divergences found and fixed:

| Divergence | Mobius | Fineage before | Fix |
|---|---|---|---|
| NPC M.Atk / M.Def | `FuncMAtkMod` `mAtk·INT.bonus²·levelMod²`, `FuncMDefMod` `mDef·MEN.bonus·levelMod` (Gremlin mDef 29.59 → 29.56) | raw XML value | folded in `NpcCatalog`; per-NPC `int` / `men` added to `npcs.json` where not 21 / 10 |
| Player caster M.Atk | untruncated double | cast path used the int display value | `PlayerCombatStats.MAtkPrecise` |
| Shield vs magic | `mDef += shldDef`, perfect block = 1 | ignored | `RollSkillDamage` rolls the shield |
| Random damage | `getRandomDamageMultiplier` (weapon `RANDOM_DAMAGE`, else `5+(int)√level`) | none | `MagicRandomPercent` |
| Failure branch | only a **player** caster halves / resists; an NPC caster keeps full damage and no crit | applied to NPC casters too | `casterIsPlayer` |
| Crit ×2.5 | only when attacker **and** target are players | any player target | `casterIsPlayer && targetIsPlayer` |
| Magic crit cap | `getMCriticalHit` capped by `MaxMCritRate` (200 ‰) | uncapped | `MaxMCritRate` in player/world stats and roll |
| Zero damage | `(int)` damage; `if (damage > 0)` so 0 = no hit | `Math.Max(1, …)` | `MagicDamageFor` returns 0 |

Correction (NPC stat-fold slice below): the slice-2 NPC M.Atk / M.Def fold multiplied the raw **double** XML base
stats. Mobius stores `CreatureTemplate` P.Atk / M.Atk / P.Def / M.Def as `int` (`StatSet.getInt` truncates), so
Gremlin M.Def is `(int)29.59 · 1.11 · 0.9 = 28.97`, not 29.56. The new fold truncates first and the slice-2 oracles
were regenerated.

Zone-traced (not a second differential matrix): buff/debuff apply/remove/expire/stack-overwrite
(`ZoneAbnormalStackTests`, `ZoneBuffStatTests`, `ZoneEffectPersistTests`, `DebuffApplyMatrixTests`);
shots consume/auto-charge/grade (`ZoneAutoShotTests`, `ZoneNpcSoulshotTests`); cast-break from
damage/stun/target death (`CastInterruptTests`, `DeferredEffectTests`, `DebuffApplyMatrixTests`).
Still out of scope: full-server oracle (Java driver is not a GameServer; `dist/libs` absent).
DualFist as a distinct type (Interlude catalog folds cestus into `Fist`) and servitor features
beyond auto-attack. Arrow consume/wrong-grade/last-arrow: `NetBowArrowTests.cs`.

### NPC stat fold (#979 NPC-stat slice)

Mobius `NPC_STD_CALCULATOR` (`FuncMaxHpMul`, `FuncMaxMpMul`, `FuncPAtkMod`, `FuncPDefMod`, `FuncMAtkMod`,
`FuncMDefMod`, `FuncPAtkSpeed`, `FuncAtkAccuracy`, `FuncAtkEvasion`) never uses the XML numbers as-is. Fineage now
folds them once, when `NpcCatalog` builds each template, so every consumer (spawns, bosses, combat, load tests)
sees Mobius values:

| Stat | Mobius | Notes |
|---|---|---|
| Max HP | `(int)(float hp · CON.bonus)` | HP/MP are **float** in the template; `getMaxHp` casts `(int)` |
| Max MP | `(int)(float mp · MEN.bonus)` | |
| P.Atk | `(int)base · STR.bonus · levelMod` | `levelMod = (level + 89) / 100` |
| P.Def | `(int)base · levelMod` | |
| M.Atk | `(int)base · INT.bonus² · levelMod²` | |
| M.Def | `(int)base · MEN.bonus · levelMod` | |
| P.Atk.Spd | `Math.round(base · DEX.bonus)` | Gremlin 253 → 278 |
| Accuracy | `round(√DEX·6 + level + (L>77: L−76) + (L>69: L−69))` | XML `accuracy` is unused (`TODO: Implement me`) |
| Evasion | `min(250, round(√DEX·6 + level + (L>69: L−69+2)))` | XML `evasion` is unused |

Per-NPC STR / CON / INT / MEN / DEX overrides come from `npcs.json` (`str`, `con`, `int`, `men`, `dex`; defaults 40 / 43 / 21 / 10 / 30 as in
`CreatureTemplate`). Eight scenarios (`npc-stats-*`, `NpcStatsMatrixTests`) compare the catalog + probe with a Java oracle
that reads the Mobius `stats/npcs` XML directly, not Fineage's JSON: Gremlin L1, Ant Recruit L33, Alligator L40, Validus L46,
Hall Keeper Captain L83 (accuracy/evasion >69 bonuses), Greyclaw Kutus raid L23 (non-default DEX/CON/STR/MEN),
a Turek archer (INT 41) and a Doll Blader (MEN 25). All `phys-auto-*` / `magic-*` oracles were regenerated, so the NPC-defence
cells of matrix rows 16 / 17 / 72 now come from Mobius XML, not from Fineage's catalog.

Before → after (Mobius-traced):

| NPC | Max HP | Max MP | P.Atk | P.Def | P.Atk.Spd |
|---|---|---|---|---|---|
| Gremlin L1 | 40 → 62 | 40 → 44 | 8.475 → 8.64 | 44.44 → 39.6 | 253 → 278 |
| Ant Recruit L33 | 702 → 1109 | 373 → 413 | 113.5 → 165.4 | 129.2 → 157.4 | 253 → 278 |
| Alligator L40 | 967 → 1527 | 479 → 531 | 176.4 → 272.4 | 156.6 → 201.2 | 253 → 278 |
| Validus L46 | 1230 → 1943 | 638 → 707 | 248.1 → 401.8 | 182.2 → 245.7 | 253 → 278 |
| Hall Keeper Captain L83 | 3836 → 6060 | 1777 → 2168 | 1099 → 2268 | 353.9 → 607.2 | 253 → 278 |
| Greyclaw Kutus (raid) L23 | 40330 → 95986 | 232 → 514 | 62.9 → 168.7 | 286.9 → 320.3 | 253 → 410 |

Other divergences found: Fineage added XML accuracy/evasion to the hit roll and omitted the `L > 69` bonuses and rounding.
`knownDivergences`: `data/npcs.json` is a snapshot that drifts from the current Mobius master for about 1,900 NPCs
(level 1,591, HP 821, P.Def 703, P.Atk 805, DEX 104 of 6,520 rows). The fold keeps JSON values where they differ and upgrades only
matching fields to full XML precision; goldens use non-drifted NPCs. A re-import is a separate decision because it changes
levels / spawns. The pilot `physical-attack-human-fighter-40` oracle stays a legacy record: its NPC-defence cells were updated
(73 → 81). Its player buff cells (Might/Focus/Haste) are now regenerated by the Java driver too (blow slice, below); whether
buff apply/remove/expire/stacking is correct is still the buffs slice.

### Blow / Lethal differential matrix (#979 slice 4)
Five scenarios (`tools/Fineage.MobiusDiff/scenarios/blow-rogue-40-*.json`, `blowMatrix: true`, tests in
[BlowLethalMatrixTests](../tests/Fineage.MobiusDiff.Tests/BlowLethalMatrixTests.cs)): Backstab 3 vs Gremlin (front refused), Backstab 3 vs Oel Mahum 53
(Lethal magic-level gate), Mortal Blow 12 vs Skeleton Guard (shield block, perfect block), Deadly Blow 10 vs Golem with Focus Death
(crit-damage stat, crit-damage add, weapon DefenceTrait 0.7), Lethal Blow vs Greyclaw Kutus (raid, not lethalable). Each emits blow rate,
allowed/crit position mod, damage with/without soulshot, ×2 crit, shield/perfect block, random-damage band and Lethal full/half/gates per side,
from the **same production functions** the server calls (`ZoneCombat.RollBlowDamage`, `RollBlowSuccess`, `RollLethal`, `RollBlowSkill`).
The Java oracle independently reads the CT0 skill XML (power, `blowChance`, effect funcs with `front`/`behind` conditions, Lethal) and the
CT0 NPC XML (DefenceTrait, raid flag).

Production divergences found by the matrix and fixed (shared pipeline code, no per-skill special-casing):
- **Lethal after a failed blow.** Each Mobius instant effect has its own `calcSuccess`; Lethal keeps the default `true`, so it rolls
  even when Backstab is refused from the front, the blow is dodged (`calcPhysicalSkillEvasion`) or the blow chance missed. Fineage
  returned before the Lethal roll. `ZoneCombat.RollBlowSkill` now rolls Lethal against the HP left after the blow.
- **calcBlowDamage folds `critDmg`, the halved `critPos` and `critDmgAdd` for every blow**, crit or not, before trait/random; the skill
  crit roll then only ×2. Fineage added the flat crit add after the crit roll and only on crit. `max(damage, 1)`; a perfect shield block
  returns 1 and a crit doubles it to 2.
- **Lethal Shot (343) is `PhysicalDamage` + Lethal 6/2** — it was non-lethal. Physical non-blow skills now roll Lethal (`RollSkillLethal`).
- **CT0 data pins** (`tools/import_skill_combat.py` now also guards `baseCritRate`, `blowChance`, `blowEffect`, `fullLethal`, `halfLethal`):
  40 `skill-combat.json` rows rewritten to CT0 (17 rows had `baseCritRate` 15 / 6 / 25 / 20 where CT0 has 0 or 10; NPC blow rows gained
  `blowChance` / `blowEffect`; 344 Lethal Blow lethal 6/2, `baseCritRate` 10).
- **Player accuracy / evasion were truncated.** `FuncAtkAccuracy` + buff funcs are folded as doubles and rounded once in
  `CreatureStat.getAccuracy` (`(int)Math.round`); Fineage truncated the base to int first (Human Fighter 40, DEX 30: 73 in Mobius, 72 in Fineage ⇒
  −2 ‰ hit chance per point), omitted the `level > 69 / 77` accuracy and `level > 69` evasion bonuses and the `MAX_EVASION` clamp for players.
  `PlayerCombatFormulas.Accuracy/Evasion` now return the unrounded fold, `ZoneCombat.RoundedAccuracy/RoundedEvasion` round it.

Oracle-driver fixes: the Java driver now reads `<effects><effect name="Buff">` stat funcs with positional conditions (previously only `<for>`),
rounds player accuracy/evasion like Mobius, and folds NPC DefenceTrait. Because of that the legacy `oracle/*` and several `oracles/stats-*`,
`oracles/magic-*` goldens were regenerated (accuracy/evasion +1 where truncation had been baked in, and the buffed legacy scenarios
are now reproducible by the independent driver). All 52 scenarios pass.

Not modelled / still open: NPC-cast blow skills still use the physical formula in the NPC path (rows carry `blowEffect`/`blowChance` now);
PvP blows against players; Lethal's attribute × trait multiplier is 1 and DEATH-trait invulnerability is not modelled; `blowRate` add-funcs
(CT0 only has mul); Fineage's `AttackTraitBonus` dagger→dualdagger fallback and Fist→`dualfist` mapping differ from Mobius's exact lookup and were not changed.
