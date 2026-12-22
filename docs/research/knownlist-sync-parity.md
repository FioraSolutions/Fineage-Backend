# Knownlist state sync parity — Mobius CT_0 Interlude vs Fineage

Research for [#1289](https://github.com/FioraSolutions/Fineage-Backend/issues/1289).

| Pin | Value |
|-----|--------|
| Fineage | `dev` at time of writing (checkout used for all `file:line` citations below) |
| Mobius | `L2J_Mobius_CT_0_Interlude` @ `e4b90cdf6095576aa86bfe3d6886395df1fc7672` ([`tools/import_npc_templates.py`](../tools/import_npc_templates.py):67) |

**Mobius reference checkout:** `ref/mobius-ct0-interlude` is gitignored; this VM had no local tree. Mobius class/method/packet names below come from Fineage port comments and [`docs/net-protocol.md`](../docs/net-protocol.md), not from a line-by-line re-read of Mobius @ `e4b90cdf` in this run.

## How to read the matrix

| Column | Meaning |
|--------|---------|
| **Trigger** | Observable change peers should see |
| **Mobius packet(s) & path** | Typical Interlude server packets and Java entry points on the pinned tree |
| **Fineage path** | Shared mechanism in this repo (`file:line`) |
| **Status** | `same` · `missing` · `different` · `extra` |
| **Test coverage** | Behavioural Net test asserting fanout, or `none` |

### Wire name mapping (Fineage Net ↔ Mobius)

| Mobius (Interlude) | Fineage Net opcode | Notes |
|--------------------|-------------------|--------|
| `CharInfo` | `EntitySpawn` (remote player) | Paperdoll, colours, cubics, speeds, etc. |
| `NpcInfo` | `EntitySpawn` (NPC / summon pawn) | |
| `DeleteObject` | `EntityDespawn` | Knownlist leave |
| `SpawnItem` (late observer) | `DropItem` on knownlist enter | [`NetKnownlistFanout.cs`](../src/Fineage.Zone/Net/NetKnownlistFanout.cs) |
| `DropItem` | `DropItem` | Fresh drop |
| `GetItem` | `GetItem` | Pickup |
| `Die` | `EntityDie` | |
| `Revive` | `Revive` | |
| `UserInfo` | `UserInfo` | Owner sheet |
| `StatusUpdate` | `StatusUpdate` | |
| `AbnormalStatusUpdate` | `AbnormalStatusUpdate` | Effect icons |
| `ChangeWaitType` | `ChangeWaitType` | Sit / stand / fake death pose |
| `ChangeMoveType` | `ChangeMoveType` | Run/walk gait + speeds |
| `Ride` | `Ride` | Mount / dismount |
| `PrivateStoreMsg` | `PrivateStoreInfo` | Store type + message |
| `PartySmallWindowUpdate` | `PartyMemberUpdate` (coalesced) | Party HP/MP/CP bars |
| `PledgeShowInfoUpdate` / `PledgeStatusChanged` | `PledgeStatusChanged` | Clan sheet (mostly self + clan online) |
| `RelationChanged` | `RelationChanged` | Optional tail after remote `EntitySpawn` |

**Audience model:** Mobius “known players” ≈ Fineage `NetWatchersOf` / reverse watcher index ([`ZoneWorld.Watchers.cs`](../src/Fineage.Zone/World/ZoneWorld.Watchers.cs):122-141) plus explicit `KnownNetPlayersOf` for gait/social ([`ZoneWorldActions.cs`](../src/Fineage.Zone/World/ZoneWorldActions.cs):358-392). CharInfo refreshes use peers-only `NetWatchersOfCharInfo` ([`ZoneWorld.Watchers.cs`](../src/Fineage.Zone/World/ZoneWorld.Watchers.cs):181-193).

---

## 1. Players

| Trigger | Mobius packet(s) & path | Fineage path | Status | Test coverage |
|---------|-------------------------|--------------|--------|----------------|
| Equip / unequip (paperdoll) | `UserInfo` + `CharInfo` via `Player.broadcastUserInfo()` (`Player.java:4179-4186`, `broadcastCharInfo` `:4194`) | `PublishGear` → `SelfUserInfo` + `FanoutCharInfoPeers` ([`ZoneWorldGear.Members.cs`](../src/Fineage.Zone/World/ZoneWorldGear.Members.cs):9-37); encode [`NetWorldEventPublisher.ToNet.cs`](../src/Fineage.Zone/Net/NetWorldEventPublisher.ToNet.cs):93-117 | same | [`NetEquipRulesTests.cs`](../tests/Fineage.Zone.Tests/NetEquipRulesTests.cs) (broadcastUserInfo comment ~417); [`NetUserInfoTests.cs`](../tests/Fineage.Zone.Tests/NetUserInfoTests.cs) |
| Weapon enchant glow (peer model) | `CharInfo` enchant effect field | `WeaponEnchant` on `EntitySpawn` / remote spawn build ([`WorldMessages.Presence.cs`](../src/Fineage.Net.Contract/Messages/WorldMessages.Presence.cs):82-85, [`NetEnterWorldProjector.cs`](../src/Fineage.Zone/Net/NetEnterWorldProjector.cs):52-54); `BroadcastUserInfo` on worn enchant change ([`ZoneWorldEnchant.cs`](../src/Fineage.Zone/World/ZoneWorldEnchant.cs):248-256) | same | [`NetEnchantAuditTests.cs`](../tests/Fineage.Zone.Tests/NetEnchantAuditTests.cs) |
| Enchant milestone announce (+6/+7/+15) | `SystemMessage` + `MagicSkillUse` (2024) to known players | `AnnounceEnchant` ([`ZoneWorldEnchant.cs`](../src/Fineage.Zone/World/ZoneWorldEnchant.cs):285-301) | same | [`NetEnchantAuditTests.cs`](../tests/Fineage.Zone.Tests/NetEnchantAuditTests.cs) |
| Clan join / leave / crest / ally (peer appearance) | `CharInfo` clan fields; clan UI: `PledgeShowInfoUpdate`, `PledgeShowMemberListAll` | `SyncClanStanding` ([`ZoneWorldClan.Persist.cs`](../src/Fineage.Zone/World/ZoneWorldClan.Persist.cs):183-206); `QueueCharInfo` → `FanoutCharInfoPeers` ([`ZoneWorldClan.Persist.cs`](../src/Fineage.Zone/World/ZoneWorldClan.Persist.cs):283-285); kick/join paths e.g. ([`ZoneWorldClan.Members.cs`](../src/Fineage.Zone/World/ZoneWorldClan.Members.cs):66-84); pledge fanout ([`ZoneWorldClan.Persist.cs`](../src/Fineage.Zone/World/ZoneWorldClan.Persist.cs):127-131) | different | Pledge packets are **clan-online audience**, not all knownlist watchers; crest on peers via `EntitySpawn` refresh. [`NetClanTests.cs`](../tests/Fineage.Zone.Tests/NetClanTests.cs), [`NetPledgeTests.cs`](../tests/Fineage.Zone.Tests/NetPledgeTests.cs) |
| Title / name colour (karma, PvP flag) | `CharInfo` / `UserInfo` name colour fields | `BroadcastPvpAppearance` → `BroadcastUserInfo` ([`ZoneWorldPvp.cs`](../src/Fineage.Zone/World/ZoneWorldPvp.cs):224-227); karma on death ([`ZoneWorldDeath.cs`](../src/Fineage.Zone/World/ZoneWorldDeath.cs):163-172) | same | [`NetPvpPkWireTests.cs`](../tests/Fineage.Zone.Tests/NetPvpPkWireTests.cs), [`NetPvpTests.cs`](../tests/Fineage.Zone.Tests/NetPvpTests.cs) |
| Clan member title (pledge command) | `CharInfo` title | `SetMemberTitle` → `FanUserInfo` + `QueueCharInfo` ([`ZoneWorldPledge.Commands.cs`](../src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs):143-146) | same | none |
| Death | `Die` + `StatusUpdate` (HP 0) | `FanoutPlayerDeath` ([`ZoneWorldDeath.cs`](../src/Fineage.Zone/World/ZoneWorldDeath.cs):281-296); knownlist reconcile on death ([`ZoneWorldDeath.cs`](../src/Fineage.Zone/World/ZoneWorldDeath.cs):174-177) | same | [`NetDeathBroadcastTests.cs`](../tests/Fineage.Zone.Tests/NetDeathBroadcastTests.cs):30, [`EnterDeadBodyTests.cs`](../tests/Fineage.Zone.Tests/EnterDeadBodyTests.cs):62 |
| Revive | `Revive` (+ vitals sheets) | `FanoutRevive` ([`ZoneWorldDeath.cs`](../src/Fineage.Zone/World/ZoneWorldDeath.cs):299-306); village/in-place ([`ZoneWorldDeath.cs`](../src/Fineage.Zone/World/ZoneWorldDeath.cs):224-277) | same | [`ZoneDeathRulesTests.cs`](../tests/Fineage.Zone.Tests/ZoneDeathRulesTests.cs):186; [`NetTeleportFanoutTests.cs`](../tests/Fineage.Zone.Tests/NetTeleportFanoutTests.cs):27 |
| Sit / stand | `ChangeWaitType` | `FanoutWaitType` ([`ZoneWorldActions.cs`](../src/Fineage.Zone/World/ZoneWorldActions.cs):337-349); store open auto-sit ([`ZoneWorldPrivateStore.cs`](../src/Fineage.Zone/World/ZoneWorldPrivateStore.cs):115-125) | same | [`SocialActionAndSitLockTests.cs`](../tests/Fineage.Zone.Tests/SocialActionAndSitLockTests.cs) |
| Run / walk (gait + speeds) | `ChangeMoveType` / move speed on `CharInfo` when `broadcastFull` | `FanoutNetMoveType` ([`ZoneWorldActions.cs`](../src/Fineage.Zone/World/ZoneWorldActions.cs):400-409); swim/mount aware speeds ([`ZoneWorldMovement.Members.cs`](../src/Fineage.Zone/World/ZoneWorldMovement.Members.cs):146-193) | same | [`NetClassSpeedTests.cs`](../tests/Fineage.Zone.Tests/NetClassSpeedTests.cs) |
| Mount / dismount | `Ride` | `FanoutRide` ([`ZoneWorldMounts.cs`](../src/Fineage.Zone/World/ZoneWorldMounts.cs):137-150); `RefreshRunSpeedAndFanout` (:118-131) | same | [`NetMountTests.cs`](../tests/Fineage.Zone.Tests/NetMountTests.cs):37,59 |
| Private store / package sell / buy | `PrivateStoreMsg`, `ChangeWaitType` (sit) | `ActivatePrivateStore` → `FanoutPrivateStoreInfo` ([`ZoneWorldPrivateStore.cs`](../src/Fineage.Zone/World/ZoneWorldPrivateStore.cs):115-126); close ([`ZoneWorldPrivateStore.Members.cs`](../src/Fineage.Zone/World/ZoneWorldPrivateStore.Members.cs):168-176) | same | [`NetPrivateStoreTests.cs`](../tests/Fineage.Zone.Tests/NetPrivateStoreTests.cs) |
| Private manufacture (recipe shop) | Same store broadcast + shop list packets | `TrySetRecipeShop` → `ActivatePrivateStore` ([`ZoneWorldManufacture.cs`](../src/Fineage.Zone/World/ZoneWorldManufacture.cs):78-80); lists ([`ZoneWorldManufacture.Members.cs`](../src/Fineage.Zone/World/ZoneWorldManufacture.Members.cs):12-35) | same | [`NetManufactureTests.cs`](../tests/Fineage.Zone.Tests/NetManufactureTests.cs) |
| Hero / noble aura (`isHero` / `isNoble`) | `CharInfo` / `UserInfo` flags | Fields on `BuildUserInfo` ([`ZoneWorldNetUserInfo.cs`](../src/Fineage.Zone/World/ZoneWorldNetUserInfo.cs):100-101); noblesse `BroadcastUserInfo` ([`ZoneWorldNoblesse.cs`](../src/Fineage.Zone/World/ZoneWorldNoblesse.cs):55-70) | same | [`NetNoblesseTests.cs`](../tests/Fineage.Zone.Tests/NetNoblesseTests.cs) |
| Transformation / polymorph visuals | `CharInfo` transform id / abnormal visual | No `poly` / `Transformation` handler in zone tree (repo-wide `.cs` search) | **missing** | none |
| Abnormal visual effects | `AbnormalStatusUpdate` (+ sometimes `UserInfo` for stat window) | `FanoutAbnormal` ([`ZoneWorldAbnormals.Tick.cs`](../src/Fineage.Zone/World/ZoneWorldAbnormals.Tick.cs):159-184); tick removes on death ([`ZoneWorldDeath.cs`](../src/Fineage.Zone/World/ZoneWorldDeath.cs):133) | same | [`ZoneAbnormalStackTests.cs`](../tests/Fineage.Zone.Tests/ZoneAbnormalStackTests.cs) |
| HP/MP/CP — party window | `PartySmallWindowUpdate` | `FanPartyVitals` → party actor ([`ZoneWorldRegen.Members.cs`](../src/Fineage.Zone/World/ZoneWorldRegen.Members.cs):75-87, [`ZoneWorldParty.cs`](../src/Fineage.Zone/World/ZoneWorldParty.cs):100-104) | same | [`NetPartyStatusTests.cs`](../tests/Fineage.Zone.Tests/NetPartyStatusTests.cs) |
| HP/MP/CP — target selection | `MyTargetSelected` + `StatusUpdate` (MAX_HP, CUR_HP) | `PublishTargetSelection` ([`ZoneWorldCombat.cs`](../src/Fineage.Zone/World/ZoneWorldCombat.cs):139-174) | different | Self target uses `TargetSelected` fanout; no `MyTargetSelected` opcode ([`ZoneWorldCombat.cs`](../src/Fineage.Zone/World/ZoneWorldCombat.cs):169-170). [`NetTargetSelectTests.cs`](../tests/Fineage.Zone.Tests/NetTargetSelectTests.cs) |
| HP/MP/CP — vitals while visible | `StatusUpdate` to knownlist on change | `FanoutVitals` ([`ZoneWorldRegen.Members.cs`](../src/Fineage.Zone/World/ZoneWorldRegen.Members.cs):75-87) | same | [`NetSkillTests.cs`](../tests/Fineage.Zone.Tests/NetSkillTests.cs) (regen rows) |
| Attack / cast speed to peers | `StatusUpdate` ATK_SPD / CAST_SPD (`Creature.broadcastModifiedStats`, `Creature.java:3660-3830`) | `BroadcastModifiedStats` ([`ZoneWorldStatBroadcast.cs`](../src/Fineage.Zone/World/ZoneWorldStatBroadcast.cs):98-124); end-of-step flush (:79-90) | same | [`NetSpeedSyncTests.cs`](../tests/Fineage.Zone.Tests/NetSpeedSyncTests.cs), [`NetCharInfoStatSyncTests.cs`](../tests/Fineage.Zone.Tests/NetCharInfoStatSyncTests.cs) |
| Cubics list on player model | `CharInfo` cubic list | `BroadcastCubics` → `BroadcastUserInfo` ([`ZoneWorldCubics.cs`](../src/Fineage.Zone/World/ZoneWorldCubics.cs):128-133); `Cubics` on `UserInfo` ([`ZoneWorldNetUserInfo.cs`](../src/Fineage.Zone/World/ZoneWorldNetUserInfo.cs):104) | same | [`NetCubicTests.cs`](../tests/Fineage.Zone.Tests/NetCubicTests.cs) |
| Fishing (peer animation) | Fishing packets to knownlist | `FanoutFishing` ([`ZoneWorldFishing.cs`](../src/Fineage.Zone/World/ZoneWorldFishing.cs):225-228, 319-322, 505) | same | [`NetFishingTests.cs`](../tests/Fineage.Zone.Tests/NetFishingTests.cs) |
| Team circle (duel team colour) | `CharInfo` team field | `Team = e.DuelTeam` on `UserInfo` ([`ZoneWorldNetUserInfo.cs`](../src/Fineage.Zone/World/ZoneWorldNetUserInfo.cs):105); duel flows in [`ZoneWorldPvp.cs`](../src/Fineage.Zone/World/ZoneWorldPvp.cs) | different | Team on sheet; peer refresh via duel `BroadcastUserInfo` paths — no dedicated matrix test. [`NetDuelTests.cs`](../tests/Fineage.Zone.Tests/NetDuelTests.cs) |
| GM invisibility | Hidden from non-GM knownlist; `DeleteObject` when hiding | AOI hide ([`ZoneWorld.Members.cs`](../src/Fineage.Zone/World/ZoneWorld.Members.cs):196-197); enter ([`ZoneWorld.More.Enter.cs`](../src/Fineage.Zone/World/ZoneWorld.More.Enter.cs):501-508); `AdminSetInvisible` ([`ZoneWorldAdmin.Status.cs`](../src/Fineage.Zone/World/ZoneWorldAdmin.Status.cs):88-120) | same | [`AdminVerbTailTests.cs`](../tests/Fineage.Zone.Tests/AdminVerbTailTests.cs):133; observation hide [`AgentObservationProjectionTests.cs`](../tests/Fineage.Zone.Tests/AgentObservationProjectionTests.cs):53 |
| Class change (peer model) | `broadcastUserInfo` | `FanoutCharInfoPeers` ([`ZoneWorldVillageMasters.cs`](../src/Fineage.Zone/World/ZoneWorldVillageMasters.cs):231-232) | same | [`ClassChangeTests.cs`](../tests/Fineage.Zone.Tests/ClassChangeTests.cs) |
| Subclass / level (peer level field) | `CharInfo` level | `BroadcastUserInfo` on subclass ([`ZoneWorldSubclass.cs`](../src/Fineage.Zone/World/ZoneWorldSubclass.cs):495) | same | [`NetSubclassTests.cs`](../tests/Fineage.Zone.Tests/NetSubclassTests.cs) |
| Relation mask (war / siege / clan) | `RelationChanged` with `CharInfo` | `SpawnRelationFrame` after peer `EntitySpawn` ([`NetWorldEventPublisher.ToNet.cs`](../src/Fineage.Zone/Net/NetWorldEventPublisher.ToNet.cs):113-114) | extra | Mobius couples relation with CharInfo; Fineage often sends separate `RelationChanged`. [`SiegeFriendTruthTableTests.cs`](../tests/Fineage.Zone.Tests/SiegeFriendTruthTableTests.cs) |

---

## 2. Summons / pets

| Trigger | Mobius packet(s) & path | Fineage path | Status | Test coverage |
|---------|-------------------------|--------------|--------|----------------|
| Servitor spawn | `NpcInfo` to region / knownlist | `SpawnServitor` → `FanoutNewNpc` ([`ZoneWorldSummons.cs`](../src/Fineage.Zone/World/ZoneWorldSummons.cs):116-156, [`ZoneWorldSpawns.cs`](../src/Fineage.Zone/World/ZoneWorldSpawns.cs):147-162) | same | [`NetSummonTests.cs`](../tests/Fineage.Zone.Tests/NetSummonTests.cs), [`BodyToMindAndSummonTests.cs`](../tests/Fineage.Zone.Tests/BodyToMindAndSummonTests.cs):119 |
| Servitor / pet despawn (dismiss, leave, upkeep) | `DeleteObject` | `RemoveSummon` → `FanoutEntityDespawn` ([`ZoneWorldSummons.cs`](../src/Fineage.Zone/World/ZoneWorldSummons.cs):212-248) | same | [`NetSummonTests.cs`](../tests/Fineage.Zone.Tests/NetSummonTests.cs) |
| Owner link (`owner` on `NpcInfo`) | `CharInfo`/`NpcInfo` owner object id | `OwnerObjectId` on spawn payload ([`WorldMessages.Presence.cs`](../src/Fineage.Net.Contract/Messages/WorldMessages.Presence.cs)); servitor title = owner name ([`ZoneWorldSummons.cs`](../src/Fineage.Zone/World/ZoneWorldSummons.cs):134) | same | [`NetSummonTests.cs`](../tests/Fineage.Zone.Tests/NetSummonTests.cs) |
| HP/MP bars (owner UI) | `PetInfo` / `SummonInfo` + `StatusUpdate` | `FanoutVitals` on damage ([`ZoneWorldSummons.cs`](../src/Fineage.Zone/World/ZoneWorldSummons.cs):291-292); `SendSummonInfo` ([`ZoneWorldSummons.cs`](../src/Fineage.Zone/World/ZoneWorldSummons.cs):200-204) | different | Owner-only `SummonInfo`; peers get `StatusUpdate` when they watch the pawn. [`NetSummonTests.cs`](../tests/Fineage.Zone.Tests/NetSummonTests.cs) |
| Pet name (first set) | `Summon.broadcastNpcInfo` | `BroadcastPetName` → `FanoutKnownlistDiff` re-enter ([`ZoneWorldPets.cs`](../src/Fineage.Zone/World/ZoneWorldPets.cs):1015,1049-1059) | same | [`ChangePetNameTests.cs`](../tests/Fineage.Zone.Tests/ChangePetNameTests.cs) |
| Pet level up (peer model level) | `broadcastNpcInfo` level field | `AddPetExp`: `FanoutSocialAction` + `FanoutVitals` only ([`ZoneWorldPets.cs`](../src/Fineage.Zone/World/ZoneWorldPets.cs):572-577) — **no** peer `EntitySpawn` refresh | **different** | [`NetPetTests.cs`](../tests/Fineage.Zone.Tests/NetPetTests.cs) (owner UI; not peer level on pawn) |
| Pet evolve (template upgrade) | `broadcastNpcInfo` / new npc id | No evolve path in [`ZoneWorldPets.cs`](../src/Fineage.Zone/World/ZoneWorldPets.cs) | **missing** | none |
| Death (servitor/pet corpse) | `Die` | `SummonDied` → `FanoutDie` ([`ZoneWorldSummons.cs`](../src/Fineage.Zone/World/ZoneWorldSummons.cs):258-279) | same | [`NetSummonTests.cs`](../tests/Fineage.Zone.Tests/NetSummonTests.cs) |

---

## 3. NPCs / mobs

| Trigger | Mobius packet(s) & path | Fineage path | Status | Test coverage |
|---------|-------------------------|--------------|--------|----------------|
| Spawn / respawn | `NpcInfo` (`Spawn.doSpawn`) | `FanoutNewNpc` → `FanoutKnownlistDiff` enter ([`ZoneWorldSpawns.cs`](../src/Fineage.Zone/World/ZoneWorldSpawns.cs):147-162) | same | [`NetRespawnVisibilityTests.cs`](../tests/Fineage.Zone.Tests/NetRespawnVisibilityTests.cs); [`NerupaSpawnTests.cs`](../tests/Fineage.Zone.Tests/NerupaSpawnTests.cs) |
| Despawn (decay, script, sweep) | `DeleteObject` | `DespawnNpc` → `FanoutEntityDespawn` ([`ZoneWorldCombat.Melee.cs`](../src/Fineage.Zone/World/ZoneWorldCombat.Melee.cs):272-310) | same | [`ZoneSpawnRespawnTests.cs`](../tests/Fineage.Zone.Tests/ZoneSpawnRespawnTests.cs) |
| Death / corpse / decay timer | `Die`; later `DeleteObject` (`DecayTaskManager`) | Melee death ([`ZoneWorldCombat.Melee.cs`](../src/Fineage.Zone/World/ZoneWorldCombat.Melee.cs):199-221); decay ([`ZoneWorldMobAi.More.cs`](../src/Fineage.Zone/World/ZoneWorldMobAi.More.cs):178-196) | same | [`NetDeathBroadcastTests.cs`](../tests/Fineage.Zone.Tests/NetDeathBroadcastTests.cs) |
| HP bar to watchers / target | `StatusUpdate` on HP change | `FanoutVitals` ([`ZoneWorldRegen.Members.cs`](../src/Fineage.Zone/World/ZoneWorldRegen.Members.cs):71-73); target click ([`ZoneWorldCombat.cs`](../src/Fineage.Zone/World/ZoneWorldCombat.cs):158-163) | same | [`TargetDamagePipelineTests.cs`](../tests/Fineage.Zone.Tests/TargetDamagePipelineTests.cs) |
| Run / walk | `ChangeMoveType` / `MoveToPawn` | NPC movement fanout ([`ZoneWorldNpcMovement.cs`](../src/Fineage.Zone/World/ZoneWorldNpcMovement.cs):265,388); leader gait copy (:188-191) | same | [`NetNpcMoveAoiTests.cs`](../tests/Fineage.Zone.Tests/NetNpcMoveAoiTests.cs) |
| Attackable flag | `NpcInfo` `isAttackable` | `Attackable` on spawn ([`NetEnterWorldProjector.cs`](../src/Fineage.Zone/Net/NetEnterWorldProjector.cs):215,245) | same | implicit in combat tests |
| Champion / blue/red mob aura | Champion minion / `setChampion` visuals on `NpcInfo` | No champion spawn flag in codebase (search for `Champion` in zone sources) | **missing** | none |
| Abnormal on NPC | `AbnormalStatusUpdate` | `FanoutAbnormal` on NPC ([`ZoneWorldRegionActivation.cs`](../src/Fineage.Zone/World/ZoneWorldRegionActivation.cs):279) | same | [`DebuffApplyMatrixTests.cs`](../tests/Fineage.Zone.Tests/DebuffApplyMatrixTests.cs) |
| NpcInfo refresh on change (name/title/type) | `broadcastNpcInfo` | Only explicit refresh paths (e.g. pet rename diff, door status); generic “field changed” broadcaster absent | **different** | none for arbitrary NPC field edits |

---

## 4. Items on ground

| Trigger | Mobius packet(s) & path | Fineage path | Status | Test coverage |
|---------|-------------------------|--------------|--------|----------------|
| Drop | `DropItem` to knownlist | `DropItemOnGround` → `FanoutDropItem` ([`ZoneWorldGround.Members.cs`](../src/Fineage.Zone/World/ZoneWorldGround.Members.cs):371-397) | same | [`NetGroundItemTests.cs`](../tests/Fineage.Zone.Tests/NetGroundItemTests.cs) |
| Pickup | `GetItem` then delete | `PickUpGroundItem` ([`ZoneWorldGround.Members.cs`](../src/Fineage.Zone/World/ZoneWorldGround.Members.cs):409-420) | same | [`NetGroundPickupBroadcastTests.cs`](../tests/Fineage.Zone.Tests/NetGroundPickupBroadcastTests.cs):18 |
| Decay / delete | `DeleteObject` | `RemoveGroundItem` → `FanoutEntityDespawn` ([`ZoneWorldGround.Members.cs`](../src/Fineage.Zone/World/ZoneWorldGround.Members.cs):423-445) | same | [`ZoneGroundPartyLootTests.cs`](../tests/Fineage.Zone.Tests/ZoneGroundPartyLootTests.cs) |
| Visible on knownlist enter | `SpawnItem` | `NetKnownlistFanout` enter branch encodes `DropItem` for `GroundItem` ([`NetKnownlistFanout.cs`](../src/Fineage.Zone/Net/NetKnownlistFanout.cs):230-234); enter burst ([`SessionLifecyclePacketHandler.Enter.cs`](../src/Fineage.Zone/Net/SessionLifecyclePacketHandler.Enter.cs):216-227) | same | [`NetMoveVisibilityTests.cs`](../tests/Fineage.Zone.Tests/NetMoveVisibilityTests.cs) |
| Leave knownlist | `DeleteObject` | `EmitLeaves` → `EntityDespawn` ([`NetKnownlistFanout.cs`](../src/Fineage.Zone/Net/NetKnownlistFanout.cs):186-217) | same | [`KnownlistPlanDiffTests.cs`](../tests/Fineage.Zone.Tests/KnownlistPlanDiffTests.cs) |

---

## 5. Doors / static objects

| Trigger | Mobius packet(s) & path | Fineage path | Status | Test coverage |
|---------|-------------------------|--------------|--------|----------------|
| Open / close / HP (siege door) | `StaticObject` / door status packet | `TrySetDoorOpen` → `FanoutDoorStatus` ([`ZoneWorldDoors.cs`](../src/Fineage.Zone/World/ZoneWorldDoors.cs):16-27); siege damage (:253-260 in [`ZoneWorldSiege.Structures.cs`](../src/Fineage.Zone/World/ZoneWorldSiege.Structures.cs)) | same | [`LiveDoorTests.cs`](../tests/Fineage.Zone.Tests/LiveDoorTests.cs), [`ZoneDoorMovementTests.cs`](../tests/Fineage.Zone.Tests/ZoneDoorMovementTests.cs) |
| Door on knownlist enter | Door info with `NpcInfo` / static object | `DoorStatus` presence follow-up ([`NetEnterWorldProjector.cs`](../src/Fineage.Zone/Net/NetEnterWorldProjector.cs):94-95) | same | [`LiveDoorTests.cs`](../tests/Fineage.Zone.Tests/LiveDoorTests.cs) |

---

## 6. Knownlist enter / leave

| Trigger | Mobius packet(s) & path | Fineage path | Status | Test coverage |
|---------|-------------------------|--------------|--------|----------------|
| Enter world — full peer state (not stale) | `CharInfo`/`NpcInfo` + `sendInfo` tail (`MoveTo`, `ChangeWaitType`, abnormals, doors) | Enter knownlist build ([`ZoneWorld.More.Enter.cs`](../src/Fineage.Zone/World/ZoneWorld.More.Enter.cs):491-520); encode [`SessionLifecyclePacketHandler.Enter.cs`](../src/Fineage.Zone/Net/SessionLifecyclePacketHandler.Enter.cs); follow-ups [`NetEnterWorldProjector.cs`](../src/Fineage.Zone/Net/NetEnterWorldProjector.cs):62-120 | same | [`EnterBurstGoldenTests.cs`](../tests/Fineage.Zone.Tests/EnterBurstGoldenTests.cs), [`EnterDeadBodyTests.cs`](../tests/Fineage.Zone.Tests/EnterDeadBodyTests.cs) |
| Move AOI — enter | `CharInfo` / `NpcInfo` (+ tails) | `NetKnownlistFanout.EmitEnter` ([`NetKnownlistFanout.cs`](../src/Fineage.Zone/Net/NetKnownlistFanout.cs):220+) via `MovementPacketHandler` ([`MovementPacketHandler.cs`](../src/Fineage.Zone/Net/MovementPacketHandler.cs):47-73) | same | [`NetMoveVisibilityTests.cs`](../tests/Fineage.Zone.Tests/NetMoveVisibilityTests.cs) |
| Move AOI — leave | `DeleteObject` (both sides for players) | `EmitLeaves` ([`NetKnownlistFanout.cs`](../src/Fineage.Zone/Net/NetKnownlistFanout.cs):186-217) | same | [`NetDisconnectDespawnTests.cs`](../tests/Fineage.Zone.Tests/NetDisconnectDespawnTests.cs), [`KnownlistPlanDiffTests.cs`](../tests/Fineage.Zone.Tests/KnownlistPlanDiffTests.cs) |
| Combat lock — no forget | Knownlist keeps war participants visible | Comment + logic [`ZoneWorld.Members.cs`](../src/Fineage.Zone/World/ZoneWorld.Members.cs):120-121 | same | [`NetMoveCancelsAttackTests.cs`](../tests/Fineage.Zone.Tests/NetMoveCancelsAttackTests.cs) |
| Same-tick add+despawn | No ghost spawn | Guard [`ZoneConsistencyRegressionTests.cs`](../tests/Fineage.Zone.Tests/ZoneConsistencyRegressionTests.cs):93 | same | that test |

---

## Prioritized gaps (follow-up issue candidates)

Grouped by player impact. Each item is intended to become its own GitHub card.

### P0 — visible wrong or missing for nearby players

1. **Transformation / polymorph visuals** — no zone mechanism; peers never get transform id on `EntitySpawn`. Scope: Interlude poly skills inventory + broadcast path.
2. **Champion mob aura** — no champion flag on spawn; parity with Mobius `setChampion` / blue-red aura on `NpcInfo`.
3. **Pet level on peer pawn** — level changes update owner `SummonInfo` and vitals but not peer `EntitySpawn` level field ([`ZoneWorldPets.cs`](../src/Fineage.Zone/World/ZoneWorldPets.cs):572-577 vs Mobius `broadcastNpcInfo`).
4. **Pet evolve** — no evolve pipeline in [`ZoneWorldPets.cs`](../src/Fineage.Zone/World/ZoneWorldPets.cs); template change would not reach knownlist.

### P1 — parity drift / untested audiences

5. **Clan pledge UI vs knownlist** — `PledgeShowInfoUpdate` / member list fanout is clan-online scoped ([`ZoneWorldClan.Persist.cs`](../src/Fineage.Zone/World/ZoneWorldClan.Persist.cs):127-131); verify non-clan peers rely only on `EntitySpawn` crest fields and match Mobius when ally/war changes.
6. **Target selection wire shape** — `MyTargetSelected` folded into `TargetSelected` + `StatusUpdate` ([`ZoneWorldCombat.cs`](../src/Fineage.Zone/World/ZoneWorldCombat.cs):169-170); confirm client colour/markers match Mobius for non-attackable targets.
7. **Duel team circle** — `Team` on `UserInfo`/`EntitySpawn` without a dedicated “team changed” test when duel starts/ends ([`ZoneWorldNetUserInfo.cs`](../src/Fineage.Zone/World/ZoneWorldNetUserInfo.cs):105).
8. **Pledge-set player title** — `SetMemberTitle` fans CharInfo ([`ZoneWorldPledge.Commands.cs`](../src/Fineage.Zone/World/ZoneWorldPledge.Commands.cs):143-146) with **no** Net test.
9. **Generic NPC `broadcastNpcInfo`** — no shared “refresh peer pawn when NPC template field changes” hub (only special cases like doors/pets); audit quest/siege spawns that mutate NPC display state.

### P2 — architecture / batching / extra wire

10. **Stat speed batching** — Mobius sends immediately on each `broadcastModifiedStats` call; Fineage batches per simulation step ([`ZoneWorldStatBroadcast.cs`](../src/Fineage.Zone/World/ZoneWorldStatBroadcast.cs):28-34). Usually invisible; document or align if step latency exceeds one client frame.
11. **`RelationChanged` as extra packet** — sent after CharInfo refresh ([`NetWorldEventPublisher.ToNet.cs`](../src/Fineage.Zone/Net/NetWorldEventPublisher.ToNet.cs):113-114); verify dual-packet ordering matches Mobius combined CharInfo relation bits on all clients.
12. **GM reappear after `/admin_vis`** — `AppearAfterInvisible` adds peers to knownlist ([`ZoneWorldAdmin.Status.cs`](../src/Fineage.Zone/World/ZoneWorldAdmin.Status.cs):123+); needs Net test that observers receive fresh `EntitySpawn`, not only GMs keeping sight.

### P3 — coverage-only (mechanism likely same)

13. **End-to-end matrix CI** — single golden test that asserts, for one moving witness: equip, buff, speed, sit, mount, store, die/revive, drop/pickup each produce the expected opcode sequence on watchers (extends [`NetStatBroadcastSourceTests.cs`](../tests/Fineage.Zone.Tests/NetStatBroadcastSourceTests.cs)).

---

## Related docs

- [`docs/net-protocol.md`](../net-protocol.md) — opcode tails (enchant glow, paperdoll, fishing, …)
- [`docs/mobius-parity-matrix.md`](../mobius-parity-matrix.md) — broader system parity
- [`docs/architecture/agent-runtime-reconnaissance.md`](../architecture/agent-runtime-reconnaissance.md) — enter vs `NetKnownlistFanout` split