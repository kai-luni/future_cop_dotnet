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

## Task

Move the ribbon strip and negative-angle scene-node draws onto the level's primary stream in C order,
decide whether the lift-249 order and the storage split need a fix, and migrate the remaining tests off
the legacy driver pair where their values depend on draw order.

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
