## Problem

The player companion keeps its spawn health while the player takes damage, and a tag query answers from the player even though retail's companion carries the same tag and precedes the player in the entity list. This can change position and distance answers for scripts that query the player tag.

## Evidence

- Retail: `gApplyPlayerHealthDamage.c:101-103` stores the new player health and copies it to `object->unkDC->unk1C`. `gSpawnCompanionEntity.c:94-102` copies the player's tag to the companion; `gSpawnQueuedEntity.c:54-59` appends the spawned companion before the player's later queued work, and `gSendMessageByTag.c:44-46` answers from the first list entry with the tag.
- Port: `src/FutureCop.Game/PlayerUnit.cs:278-287` subtracts health without mirroring it to `ChildDC`; the co-op path at `:266-270` calls the other player's same non-mirroring helper. `src/FutureCop.View/LevelScene.cs:1490-1504` asks ordinary units first and players second, while `PlayerCompanionEntity.cs:9-12` keeps the companion outside `EntityWorld.Units`. `tests/FutureCop.Assets.Tests/BaseEntityReceiverQueryTests.cs:85-93` currently pins the player's answers for selectors 0-4, 7 and 8.
- `src/FutureCop.View/Shot.cs:115-116` still says the type-0x12 companion is not a port entity; `PlayerCompanionEntity` makes that clause false.
- Related pkg-1229 limits remain recorded: solo selector 5 throws because retail reads an unknown null-page word (`src/FutureCop.Game/EntityLifecycle.cs:337-398`), and the final review classified tag receivers of types 10, 12, 25, 27, 29, 31, 34 and 38 as unmodelled. No shipped effect is known for those limits.

## Task

Mirror player health to the companion on damage, after pinning healing and respawn behaviour from C. Ask the companion before its player in the message-12 tag path and update the receiver test to expect the companion's words. Remove only the false `Shot.cs` clause. Record solo selector 5 and the unmodelled receiver types as measured limits unless this work pins and implements them; do not guess the null-page word.

## Acceptance

- A production-path query on the player tag reaches the companion first and returns its health, group, team and position words; the co-op damage path mirrors both players correctly.
- Healing, respawn and retirement keep the companion's health and dead flags consistent with the cited C, with exact `file:line` evidence.
- Selector 5 and the unmodelled receiver list remain explicit recorded limits, not silent omissions.
- Regression tests with mutation proof: omit the health mirror or reorder the tag lookup, require the corresponding RED, restore byte-identically, force a clean rebuild and require GREEN.
- Kai's gameplay check when a visible gauge or script branch exposes the difference.

Status: partial — pkg 1230 rework on `task/1230-rework-1` preserves retirement refill and corrects the info+0xDE timer/effects rule; the listed receiver limits and gameplay gate remain open.

`gRetirePlayerUnit.c:93-105` reads and clears `info+0xDE` before the base retirement guard:
ordinary deaths use 1200 ticks and cue 0x41, while the sinking state selects 150 ticks and suppresses
initial effects. Repeat ordinary retirement is pinned in `PlayerLifecycleDeathTests` and
`ChaseCameraShakeUnitTests`; the sinking timer test transfers the surface writer explicitly and
is not proof that its CONFT fixture enters that state organically. The shipped M2C frame surface
path is exercised separately in `RetirementHornTests`. Restoring the death-count selector, removing
the clear, or unconditionally running retirement effects makes their targeted tests RED; each source
was restored byte-identically and force-rebuilt GREEN.

- **Acceptance 1 (production tag query reaches companion first; co-op damage mirrors both players):** **COMPLETED**. `LevelScene.QueryMessageByTag` asks each unswept companion before its player (`gSpawnCompanionEntity.c:95`, `gSpawnQueuedEntity.c:54-59`, `gSendMessageByTag.c:44-49`), including pre-sweep retention of a `RuntimeId == 0` companion until `LevelScene.SweepRetiredEntities` unlinks it (`gSweepRetiredEntities.c:50`). `PlayerUnit.ApplyHealthDamage` mirrors `Health` to `ChildDC.Health` (`gApplyPlayerHealthDamage.c:101-102`). Verified via real RPNS VM op-47 bytecode (`RpnsScriptVm.Execute`) across all 14 missions (`BaseEntityReceiverQueryTests`) and a real 2P Crime War `CW/M2C.MIS` scene (`SelectCrimeWar2P`, `PlayerCompanionShotContactTests`).
- **Acceptance 2 (healing, respawn, retirement health and dead flags consistent with C):** **COMPLETED**.
  - **Completed:**
    - Healing (`gApplyPlayerResupply.c:163`): verified via real `LevelScene.Pickups` (`PickupItems.Update`) that healing writes `player.Health` alone without overwriting `companion.Health`.
    - Dead flags, masks, and session vs non-session retirement (`gRetirePlayerUnit.c:102-107,132-137`, `gUpdatePlayerEntity.c:232-233`, `gRespawnPlayerEntity.c:129-132,162-166`): `PlayerUnit.Retire` sets `DeadIdBit` (`0x800000`) on both player and companion `RuntimeId`; in `active == 1` sets `DeadFlags` (`0xA5`) and countdown; in `active != 1` skips `0xA5`/countdown/sound `0x41`/kill credit, runs `FirstTeamRetirement`, and installs `RetiredHandlerActive` on both player and companion (`gHandleRetiredPlayerMsg` / `gDispatchRetiredPlayerChildMessage`, answering `0` to message 12). `PlayerUnit.Tick` clears `~DeadFlags` (`~0xA5 == -0xA6`, `asm/us/main.s:84984`), and `PlayerUnit.Respawn` clears `DeadIdBit` on `RuntimeId` rather than `Flags`, preserving `PairGateFlag` (`0x800000`) across respawns.
    - Retirement health reset (D5): `PlayerUnit.Retire` copies the player's `MaxHealth` into the companion and player in the session-active branch, as `gRetirePlayerUnit.c:110-112` and `asm/us/main.s:85294-85300` do. `PlayerCompanionCollisionTests.CompanionLeavesAndReentersTheSweepWithItsPlayer` asserts both stores separately. The old out-of-package assertion `Assert.True(player.Health < 0);` in `EnemyFireSceneTests` ran after `while (!player.Dead && frames++ < 2000) Frame();`, hence after the C refill; it now checks the lethal negative health before deferred retirement and both refilled values afterward.
    - **Completed (feedback assertion and gauge cue):** `PlayerHitFeedbackSceneTests.DeathPlaysCue041AndTheRetireGaugeEdgePlaysCue0E` also had the old assertion `Assert.True(player.Health < 0);` after that loop; `gRetirePlayerUnit.c:104-112` and `asm/us/main.s:85294-85300` disprove it. The revised test observes lethal health before deferred retirement, asserts both refills and still verifies the mixer plays `0x41` and `0x0E`. Its observed `0x0E` occurs before retirement: `gUpdatePlayerEntity.c:210` publishes health and `gSetEntityGaugeValue.c:50-64` plays falling-edge sounds. In the active session `gRetirePlayerUnit.c:104-131` does not call the gauge setter; removal of the port's extra empty-gauge call is pinned by `ActiveRetirementDoesNotPublishAnEmptyGauge` (restoring it fails expected 1000/actual 0). The C setter is in the non-session branch at `:132-137`; `NonSessionRetirementPlaysGaugeEdgeCue0E` separately verifies its state-2 to state-1 retirement edge and mixer cue while confirming `0x41` is absent there.
- **Acceptance 3 (Selector 5 and unmodelled receiver types remain explicit recorded limits; false `Shot.cs` clause removed):** **COMPLETED**. False `Shot.cs:115-116` clause removed. Solo selector 5 throws with exact C/asm attribution (`EntityLifecycle.cs:370-398`), and unmodelled tag receiver types `10, 12, 25, 27, 29, 31, 34, 38` remain explicitly documented limits.
- **Acceptance 4 (regression tests with mutation proof):** **COMPLETED for implemented scope** (`PlayerCompanionShotContactTests`, `PlayerCompanionCollisionTests`, `BaseEntityReceiverQueryTests`; prior M5 health mirror, M6 tag lookup order, M7 respawn `PairGateFlag` mask). For D5, separate player and companion refill omissions each fail the respective assertion (expected 1000, actual 997, 1/1 each) after `--no-incremental` rebuild; byte-identical restoration and another forced rebuild pass the retirement regression.
- **Acceptance 5 (Kai gameplay check):** **OPEN** (manual gameplay gate).
- **Merge with TODOs 361-362 (merge `1ac3281`):** no production change to the health mirror or tag order. The op-47 damage fixture now fires along the open -Z lane, because the map ray stops its former +X bolt at the CONFT base walls (see TODO 357).
- **Excluded prior commit:** Rejected candidate `9265184fb025516aa477db398b84056fa151c2fe` must remain excluded (contains D1–D6 defects and cemented a non-C respawn health assertion).
