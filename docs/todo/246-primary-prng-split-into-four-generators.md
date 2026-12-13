## Problem

Retail has one primary random stream, `func_80019668`. The port keeps four independent `RetailRandom`
instances that all claim to be that stream and all start from the same default seed. Draws that retail
interleaves in one sequence are replayed separately per subsystem, so no subsystem's draw shifts the values
another subsystem receives.

## Evidence

- C: `src/game/utilities/gAdvancePrimaryPrng.c` (`func_80019668`) advances one global state table through
  one cursor (`gPrimaryPrngCursor`); its caller list includes `gUpdateChaseCamera`, `gComputeEffectEndPoint`,
  `gBeamPartUpdate`, `gSpawnSceneNode`, `gBuildNodePlacement`, `func_8003526C` and `func_80069D68`.
  C host: `tests/host/leaf_hundred_a_harness.c:89` (`@leaf 80019668`). `gInitializeMissionModule.c:193`
  seeds it once per mission (`gSeedPrng`), before `gInitScriptVmState` (`:196`) and the spawn state (`:216`).
- Port: `RetailRandom(int seed = 0x457)` (`src/FutureCop.Game/Mech/MechWorld.cs:18`) is instantiated four
  times on the level path:
  1. `LevelScene._weaponRandom` (`src/FutureCop.View/LevelScene.cs:388`), used by the spawn factory
     (`:191`), the weapons (`:422`) and the map tile animations (`:1414`);
  2. `CsacUnitSpawner.Random` (`src/FutureCop.Game/CsacUnitSpawner.cs:952`), created because
     `LevelScene.cs:726` passes no generator; used by the script VM (`:742`), the purchase pads (`:759`),
     the type-11/linked-prop animations (`:900`, `:916`) and the army world
     (`src/FutureCop.View/LevelSceneArmy.cs:62`);
  3. `SkyCaptainSystem.Random` (`src/FutureCop.View/LevelSceneSkyCaptain.cs:108`);
  4. `MechWorld.Random` (`src/FutureCop.Game/Mech/MechWorld.cs:77`), drawn by
     `src/FutureCop.Game/Mech/MechAnimation.cs:42`.
- `LevelScene.cs:383-387` states that retail draws from one global stream and that the scene keeps one
  generator per level, which only holds for the weapon instance.
- Open PR #67 adds one more `_csacSpawner.Random.Next` site in `LevelScene.cs`; it does not change the
  instance count.

## Task

Create one primary stream per level and hand that instance to every `func_80019668` consumer above
(spawner, weapons, spawn factory, tile animations, Sky Captain, mech world). Keep the secondary stream
(`SecondaryPrng`, `func_800196C4`) separate.

## Acceptance

- All four consumers reference the same generator instance on the production level path.
- A regression through the production path shows that a draw by one consumer (for example a weapon draw)
  changes the next value another consumer (for example the CSAC spawner) receives; it fails with
  separate instances restored.
- The full retail suite stays green; golden tests whose values change are regenerated only from C/disc
  evidence, not adjusted to the new port output.

## Status

BLOCKED: the frame-order prerequisites in todos 256 and 257 come first. Three attempts in package 1214, none
changed production code: `cd7b6d8` (first worker), `d85ef4b` (second worker, recorded on the todo 244
head) and the expert attempt on base `7a26694` (retail Assets 4928/0/0, Gpu 144/0/0, exit 0).

The merge itself is small and its load order is settled. The expert attempt implemented it, ran the full
retail suite and reverted it:

- One `RetailRandom` per level, handed to the walker world (`MechWorld.Random` settable), the
  `CsacUnitSpawner` constructor (so the VM state, pads and army world follow), `SkyCaptainSystem.Random`,
  the weapons, the spawn factory and the tile animations.
- Captain load draws at the record's request in the archive walk. `SkyCaptainSystem.SpawnFromRecords`
  is split into a draw-free `PrepareFromRecords`, which picks the record and sets team, model and strategy
  units, and `CompleteSpawn`, which runs `Create` and its four draws (`gInitHoverEnemy.c:263`,
  `gInitStrategicDrone.c:198,207,217`). `PurchasePadSystem.LoadFromMission` gets a `loadActor(offset)`
  callback, invoked for every `Cact` request after its inline load scripts passed
  (`gCreateModuleAssetFromHeader.c:74-83`). The scene calls `CompleteSpawn` when the offset is the
  Captain record's `HeaderOffset`. `droneTeam` is gated on `Record` instead of `Drone`, and the
  `ExtraRadialRecipients` registration moves behind `CompleteSpawn`.
- Measured load stream on CONFT (draw probe): VM 36 (`RpnsVmState.InitRetailRandomState`), then Cfun 57
  and pads 30 (87 draws), then Csac 36, then the Captain's 4 at Cact 287 (`0x18AA98`). The next draw
  is therefore #164.
- C cross-check: the original `gSeedPrng.c`, `gNextLcgRand.c` and `gAdvancePrimaryPrng.c`, compiled on
  the host with seed `0x457`, give #160 = `1897196941` (today's pin in
  `LevelSceneMapZoneTargetTests.EnableObjectivesConsumesSharedRngInRetailRequestOrder`) and
  #164 = `-100260823`.
- Disc: Cact 287 carries flags `0x92348`. Bit 3 makes it always active (`gCullActiveEntitiesSolo.c:142`),
  so retail ticks the Captain on every message 6. Across CONFT, HK, JOKE, SLIM and OVMP, the only
  entity requests after the selected Captain record are gated-out type-0x25 copies, Csac spawners,
  definition records 0x57..0x5E and the JOKE/SLIM type-10 lift 249, which has no draw.
- Result: retail Assets 24 failed / 4904 passed, with or without the message-6 chain fix from 256. The
  failing tests are the 12 `LevelSceneRasterGoldenTests` cases, `PeriodicParticleEmitterTests`
  (43 -> 48 pixels), `SplitScreenViewTests` (base hash), the load-order pin above and nine behavioural
  fixtures whose scenario was chosen on the split streams: `ArmyFireSoundTests` (unit 7),
  `EntityScriptScoringTests`, `LockedBeamBranchTests`, `MovingCollisionCenterTests` (725 -> 700),
  `RepeatedPortraitRequestTests` (ring count 1 -> 2), `SkyCaptainUnitCountTests`, two
  `TurretSkyCaptainDamageTests` and `UnitHitAndDeathAnimationTests`.

The golden replays cannot be re-derived until the port's frame order matches retail for every consumer
they reach. A per-draw probe (call site and frame) on all 13 failing scenarios, compared with
`gRunSoloSessionFrame.c:177-212` and `gStepGameplayFrameTime.c:111-112`, finds three misplaced
consumers:

1. The Sky Captain ticks after the whole registry walk (`LevelScene.cs:1679`, legacy `:1579`). Retail
   appends it to `D_8009FA40` at its load spawn (`gAppendEntityToList.c`), before every Csac unit spawned
   later. The probe shows same-frame Captain and Csac-unit draws in `SkyCaptainUnitCountTests` (4 frames),
   `ArmyFireSoundTests` (5) and `EntityScriptScoringTests` (2). This is todo 256.
2. The Cfun script timers (`PurchasePadSystem.TickTimers`, `func_80049564`) run inside the `:181`
   map-zone phase (`LevelScene.cs:1715`). Retail ticks them at `:211` (`func_80026D9C`), after the
   player tick (`:183`) and the spawners (`:210`). In the CONFT raster replay, frames 12 and 55 draw
   timer values before that frame's weapon and emitter draws, the reverse of retail. In
   `RepeatedPortraitRequestTests`, the only non-Captain draws of frame 1 are two timer-script draws, and
   the ring then holds a second entry. This is todo 257.
3. The map tile animations step at `LevelScene.cs:1414` (after `:181`). Retail steps them in
   `gStepGameplayFrameTime.c:112`, before the session frame. No failing replay reaches a tile
   animation draw, so the move belongs in this todo, not in a prerequisite.

Every other probed site already sits in its retail phase: map-zone rescans at `:181`, message 4 at
`:182`, weapon, emitter and ribbon-emitter draws at `:183`, and unit spawns at `:210`.

## Open

Once 256 and 257 have landed:

1. Re-apply the merge and the load split described in Status, and move the tile-animation step to the
   `gStepGameplayFrameTime` position next to `_textureAnimations.Advance` (`LevelScene.cs:1381`).
2. Add the interleaving regression from acceptance bullet 2, plus the load pin at draw #164, which the
   C cross-check fixes at `-100260823`.
3. Re-run the draw probe on every changed test. Re-derive a value only for a scenario whose draws are
   all in retail phase and chain order. Attribute each change to the draw indices that moved between
   consumers, and show that reverting the merge reproduces the old value.
4. Migrate `EntityScriptScoringTests`, or record it as port-only: it runs the legacy
   `AdvanceWalker` + `AdvanceSkyCaptain` pair, whose phase order is not retail (`:182` before message 6,
   zone and timers after the spawners).

Residuals that do not block the changed goldens (no failing scenario reaches them):

- `gBuildRibbonBeamStrip.c:354-356` draws three values per interior strip point from the primary stream.
  The port draws one seed (`LevelWeapons.cs:1114`) and replays the strip from a private generator
  (`:1363`, `BeamGeometry.Ribbon`/`Arcs`). The CONFT replay constructs no ribbon generator.
- `gSpawnSceneNode.c:301-323` draws for negative type-0x60 angles. These are not modelled
  (`MapObjectRegistry.cs` `SceneProp.Basis` remarks) and are reached by 44 of HK's 151 records only.
- The `EntityWorld` half of message 6 is walked before the whole registry (`LevelScene.cs:1676-1678`),
  not interleaved in chain order. No probed `EntityWorld` member draws during message 6.
- Retail seeds from `gGlobalTick` (`gInitializeMissionModule.c:180,193`). The port keeps `0x457`.
