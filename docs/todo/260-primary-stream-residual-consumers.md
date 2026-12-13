## Problem

Todo 246 put every modelled `func_80019668` consumer of a level on one primary stream, in retail frame
phase and chain order. A few consumers and orderings stay outside that stream or that order. None of them
is reached by the scenarios whose goldens 246 re-derived, but each one shifts the shared sequence for
every later consumer once a scenario reaches it.

## Evidence

- Ribbon beams: `gBuildRibbonBeamStrip.c:354-356` draws three primary values per interior strip point.
  The port draws one seed (`LevelWeapons.cs:1114`, `beam.WobbleSeed`) and replays the strip from a
  private `RetailRandom` (`LevelWeapons.cs:1363`).
- Scene nodes: `gSpawnSceneNode.c:301-323` draws for negative type-0x60 angles. The port does not model
  that branch (`MapObjectRegistry.cs:641` remarks). HK reaches it with 44 of its 151 records.
- Storage split: `LevelScene.BroadcastMessage6` walks the `EntityWorld` half before the whole
  `LiveObjectRegistry`, not interleaved in `D_8009FA40` chain order (labelled deviation in the code). No
  probed `EntityWorld` member draws during message 6.
- Load placement: in JOKE and SLIM the type-10 lift 249 follows the selected Captain record in the
  archive, but `PlaceMissionObjects` registers it before the Captain's chain ordinal is taken, so it
  ticks before the Captain. The lift draws nothing and reads no Captain state.
- Seed: retail seeds from `gGlobalTick` (`gInitializeMissionModule.c:180,193`); the port keeps `0x457`.
- Legacy drivers: `LevelScene.AdvanceWalker` + `AdvanceSkyCaptain` run the spawners before the map-zone
  and timer phases and step the player outside `:183`. 37 test files still call them; their draws are not
  in retail order (the per-draw probe of todo 246 classifies them as legacy).
- Turret trajectory: `TurretSkyCaptainDamageTests` pins the coarse-gate-only frame 99 and the first
  contact at 100 on the shared-stream trajectory. The todo-183 QEMU case covered the earlier
  trajectory (175/176); the new frames come from the ported pair code and were not re-run in QEMU.
- Split-frame player order: `LevelScene.StepSecondPlayer` (`LevelScene.cs:3007-3008`) runs P2's
  locomotion (`MechPlayer.Update`, `LevelScene.cs:3169`) before P1's weapon input
  (`_weapons?.Advance`, `LevelScene.cs:3089`) and P1's chase-camera update and shake draws
  (`ChaseCamera.Step`, `LevelScene.cs:3109`; `ShakeJitter` draws two func_80019668 values,
  `ChaseCameraState.cs:615-623`). P2's func_80044B34 animation draws take `MechWorld.Random`, which is
  the level's primary stream (`LevelScene.cs:2516-2519`; `MechAnimation.cs:42,79,85`), and both chase
  cameras draw from that stream too (`LevelScene.cs:3531-3532`). Retail runs P1's whole func_800588D4
  before P2's update: the message-6 broadcast (`gRunSoloSessionFrame.c:180`, `gRunSessionFrame.c:228`)
  walks the active entity table D_800A8F90 in order (`gBroadcastEntityMessage.c:47-53`), the player
  handler dispatches message 6 to gUpdatePlayerEntity (`gHandlePlayerEntityMsg.c:94-95`), and
  func_800588D4 runs gWeaponSlotInput (`gUpdatePlayerEntity.c:290`) and gUpdateChaseCamera (`:292`)
  before the next entity starts.
- Frame phase order: the port runs the player update at the `:183` equivalent — `RunEntityWorldTick`
  called from `AdvanceFrame` (`LevelScene.cs:1474`, the shared path of `AdvanceSoloFrame` and
  `AdvanceSplitFrame`) — after the map-zone triggers (`LevelScene.cs:1467`) and the deferred entity
  updates (`LevelScene.cs:1471`); `BroadcastMessage6` (`LevelScene.cs:1465`, body `:1733-1743`) walks
  only the EntityWorld and the registry, not the player. Retail runs the player inside the `:180`
  message-6 broadcast, before both: `gRunSoloSessionFrame.c:180-183` and `gRunSessionFrame.c:228-231`
  order broadcast, map-zone, deferred, world tick. The port's note (`LevelScene.cs:1455-1456`) records
  `:183` after `:180`, so message 6's army handlers see the previous frame's player positions.

## Task

Move the ribbon strip and negative-angle scene-node draws onto the level's primary stream in C order,
decide whether the lift-249 order and the storage split need a fix, and migrate the remaining tests off
the legacy driver pair where their values depend on draw order. Also decide whether the split frame
must run P1's whole func_800588D4 (weapon input and chase camera included) before P2's locomotion, as
retail does; probe a CONFT split scenario first, because the order only shifts the shared sequence
when P2's locomotion actually draws.

## Acceptance

- The ribbon strip draws its three values per interior point from the primary stream
  (`gBuildRibbonBeamStrip.c:354-356`); a production-path regression fails with the private generator
  restored.
- The negative type-0x60 angle branch draws from the primary stream on HK; regression as above.
- The todo-183 QEMU pair case is re-run on the shared-stream turret trajectory and confirms frames 99/100,
  or the test is re-pinned from that run.
- Full retail suite green; every changed golden attributed with the per-draw probe and a separate-stream
  mutation, as in todo 246.

## Open

- The `gGlobalTick` seed is a playtest-visible difference only; keep `0x457` for reproducible tests unless
  a seed source is ported.
- No probe yet shows whether a CONFT split scenario draws from the stream during P2's locomotion (the
  func_80044B34 draws fire only on the clip's 0x40/0x20 flag bits, `MechAnimation.cs:79,85`), so the
  split-frame order above is unprobed, not a demonstrated golden shift.
- The frame phase-order residual above (player update at the `:183` equivalent instead of inside the
  `:180` message-6 broadcast, before the map-zone and deferred phases) predates this package and is
  unreached by the probed goldens as far as we know; it must be probed before any claim of a golden
  shift or a fix.
