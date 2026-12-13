## Problem

Retail has one primary random stream, `func_80019668`. The port keeps four independent `RetailRandom`
instances that all claim to be that stream and all start from the same default seed. Draws that retail
interleaves in one sequence are replayed separately per subsystem, so no subsystem's draw shifts the values
another subsystem receives.

## Evidence

- C: `src/game/utilities/gAdvancePrimaryPrng.c` (`func_80019668`) advances one global state table through
  one cursor (`gPrimaryPrngCursor`); its caller list includes `gUpdateChaseCamera`, `gComputeEffectEndPoint`,
  `gBeamPartUpdate`, `gSpawnSceneNode`, `gBuildNodePlacement`, `func_8003526C` and `func_80069D68`.
  C host: `tests/host/leaf_hundred_a_harness.c:89` (`@leaf 80019668`).
- Port: `RetailRandom(int seed = 0x457)` (`src/FutureCop.Game/Mech/MechWorld.cs:18`) is instantiated four
  times on the level path:
  1. `LevelScene._weaponRandom` (`src/FutureCop.View/LevelScene.cs:359`), used by the spawn factory
     (`:191`), the weapons (`:393`) and the tile animations (`:1347`);
  2. `CsacUnitSpawner.Random` (`src/FutureCop.Game/CsacUnitSpawner.cs:940`), created because
     `LevelScene.cs:694` passes no generator; used by the script VM (`:710`), the purchase pads (`:728`),
     `:854` and the army world (`src/FutureCop.View/LevelSceneArmy.cs:62`);
  3. `SkyCaptain.Random = new()` (`src/FutureCop.View/LevelSceneSkyCaptain.cs:107-108`);
  4. `MechWorld.Random` (`src/FutureCop.Game/Mech/MechWorld.cs:77`), drawn by
     `src/FutureCop.Game/Mech/MechAnimation.cs:42`.
- `LevelScene.cs:354-357` states that retail draws from one global stream and that the scene keeps one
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

Blocked on the retail draw **order**, not on the plumbing. The one-instance change is small (a single
`RetailRandom` field, `CsacUnitSpawner` ctor, `SkyCaptainSystem.Random`, a settable `MechWorld.Random`)
and was tried end to end on base `79cb223`: first acceptance bullet and the interleaving regression
work, but the merged stream re-values everything downstream - 26 of 4898 retail tests fail
(`Failed: 26, Passed: 4872`) - and those values cannot be re-derived from the C while the load-time
draw position of the Sky Captain is unresolved (`## Open`). Production code left unchanged; nothing
re-pinned.

## Open

Prerequisites before the three known consumers can share one instance.

1. **Sky Captain spawn draws sit at the wrong point in the stream.** Retail runs the type-0x25 message-2
   chain inside the `func_80024EC8` walk, at the record's archive position: `gInitHoverEnemy`
   (`func_800320E4`) draws at `gInitHoverEnemy.c:263`, and `gInitStrategicDrone` (`func_800331CC`,
   called from `func_800357C0`) draws at `gInitStrategicDrone.c:198,207,217` - four draws, exactly the
   port's `LevelSceneSkyCaptain.cs:431,443,479,503`. In `PA/CONFT.MIS` the `Cact` type-0x25 records are
   the *last* entity records: ids 287, 295, 296, 297 at `0x18aa98`, `0x18ae64`, `0x18af94`, `0x18b0c4`,
   i.e. after the 30 type-95 pads (`0x17a794`..`0x17b770`), after the 89 type-0x60 props and after the
   `Csac` blocks of `0x182138`..`0x18a9b8`. `LevelScene.EnableObjectives` spawns the Captain at `:575`
   with `SpawnFromRecords` at `:624`, before `PurchasePadSystem.LoadFromMission` at `:738`, so sharing
   the stream would consume those four draws *before* the 30 pad and 36 Csac loads that
   `tests/FutureCop.Assets.Tests/LevelSceneMapZoneTargetTests.cs:489-509` pins (that test is the first
   failure of the attempt: `pads.Random.Next()` and the pad/spawner timers shift).
2. **Four 0x25 records against one port Captain.** Retail spawns every `Cact` record through its handler,
   so CONFT runs the type-37 spawn chain four times; `SkyCaptainSystem.SpawnFromRecords`
   (`LevelSceneSkyCaptain.cs:274-276`) keeps one. The merged stream's load offset depends on a
   spawn-count question this todo does not own.
3. **The `Cact` walk is still two passes** (todo 244: `LevelScene.cs:876-900` vs `gLoadActorChunk.c:157-164`),
   so the archive position of the prop and type-11 draws on this stream is not settled either.
4. **Blast radius of the merge at base:** 12 `LevelSceneRasterGoldenTests` theory cases, the
   `SplitScreenViewTests` base hash, `PeriodicParticleEmitterTests.ConftFrame120DeltaIsExactlyTheQueuedPointTiles`
   (43 -> 49 changed pixels), the two `LevelSceneMapZoneTargetTests` load-order tests, and ten
   behavioural tests that read stream-driven words (`ArmyFireSoundTests`, `EntityScriptScoringTests`,
   `MovingCollisionCenterTests`, `PurchasePadInputEdgeTests`, `RepeatedPortraitRequestTests`,
   `SkyCaptainProjectileTests`, `SkyCaptainUnitCountTests`, two `TurretSkyCaptainDamageTests`,
   `UnitHitAndDeathAnimationTests`). Only the plumbing and the regression are deliverable on this base.

Plan once 1-3 are settled: one `RetailRandom` per level handed to the spawner, weapons, spawn factory,
tile animations, Sky Captain and mech world; `gInitScriptVmState`'s 36 draws
(`gInitScriptVmState.c:44-54`) must stay the level's first draws
(`gInitializeMissionModule.c:196` before `gInitMissionSpawnState` at `:216`); then re-pin the digests
with per-consumer attribution (revert the merge -> the old hashes reproduce).
