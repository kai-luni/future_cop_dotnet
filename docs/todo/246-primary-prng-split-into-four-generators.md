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

Blocked on the retail **frame-time** draw order, not on the plumbing or the load order. Second attempt on
base `7be87fc` (todo 244 delivered: one archive-order Cact walk, `7ca6542`). Re-measured baseline: retail
Assets 4904 / 0 / 0, exit 0. The one-instance merge and the Captain load-position fix were implemented and
verified end to end, then reverted byte-identically (BLOCKED route: production left unchanged, nothing
re-pinned). Resolved versus the first attempt (`cd7b6d8`):

- First-attempt Open 3 (two-pass Cact walk) is fixed in this base by todo 244.
- First-attempt Open 2 (four 0x25 records vs one Captain): in 1P CONFT only Cact 287 (`0x18aa98`) passes its
  inline load-script gate; Cact 295 (`0x18ae64`) fails under `GameSession[SessionPlayerCount]=1` (probe over
  `PA/CONFT.MIS`, `gCreateModuleAssetFromHeader.c:70-83`). Retail spawns one Captain in 1P.
- First-attempt Open 1 (Captain load draw position): Cact 287 is the **last draw-bearing archive request**.
  All 36 positive-delay Csac precede `0x18aa98`; the four Csac after it (ids 291/293/294/298) carry
  `RespawnDelayRaw=-6000` (scaled `-30000`, no draw, `gRegisterUnitSpawner.c:129-136`); the 89 type-0x60 props
  draw 0 (all non-negative yaw/roll/pitch, scales `40,40,40`, so `gSpawnSceneNode.c:305/313/322/334` are
  unreachable); type-11/linked-prop spawns draw 0 at load (`UnitAnimation` only stores the delegate;
  `gInitType11Entity.c` has no `func_80019668`). The load walk therefore consumes VM 36 + Cfun/pads/Csac 123 =
  159 draws, then the Captain's 4. Spawning the Captain **after** `PurchasePadSystem.LoadFromMission` restores
  the VM/pad/Csac goldens (verified: 3 load-order victims flip back to green;
  `EnableObjectivesConsumesSharedRngInRetailRequestOrder` then fails only on its final `pads.Random.Next()`,
  which becomes draw 164 = `-100260823` instead of draw 160 = `1897196941`).

The remaining blocker is the Captain's **frame-time tick position**, a documented interim deviation
(`LevelSceneSkyCaptain.cs` remarks: "Interim orchestration until StrategicDroneHandler (func_800357C0) ...
land on the game side"). Retail reaches the type-37 handler through `gBroadcastEntityMessage(6, ...)` at the
drone's entity-list position (`gRunSoloSessionFrame.c:183`; `gBroadcastEntityMessage.c:47-53` walks
`items[0..count-1]` ascending with an `id>0` guard). The port drives the Captain separately in
`SkyCaptainSystem.Advance` after the entity + registry walks. With separate instances that deviation is
latent; merging the stream makes the Captain's frame draws shift every other consumer, so the raster/particle
goldens cannot be re-derived from retail order until the Captain ticks at its retail list position. Measured
blast radius (full retail suite, `FC_REQUIRE_RETAIL=1` + disc env): minimal merge (Captain still early)
19 failed / 4885 passed; merge + load repositioning 24 failed / 4880 passed — the repositioning fixes 3
load-order victims but re-values 8 Captain-spawn-dependent tests (the first attempt's fallout:
SplitScreenView, ArmyFireSound, MovingCollisionCenter, SkyCaptainUnitCount, 2×TurretSkyCaptain,
UnitHitAndDeath, LockedBeamBranch). The raster digests differ between the two placements, so they are
sensitive to both the Captain load position and its frame draws.

## Open

Smaller prerequisite list (supersedes first-attempt Open 1-3, resolved above).

1. **Captain game-side entity integration (the frame-order prerequisite).** Port `StrategicDroneHandler`
   (`func_800357C0`) / the `func_800331CC` init so the Captain is a member of the entity list ticked by the
   message-6 broadcast at its archive position, replacing the separate `SkyCaptainSystem.Advance` interim
   deviation. Until then the merged stream's frame-time order diverges from retail and the frame-time goldens
   are not retail-faithful.
2. **Re-derive the changed goldens with per-test attribution once 1 lands.** Load-order `pads.Random.Next()`
   = draw 164 = `-100260823` (159 load + 4 Captain draws precede it: `gInitializeMissionModule.c:196` VM 36,
   `gLoadScriptTimers.c:91` / `gRegisterUnitSpawner.c:129-136` Cfun/pads/Csac 123, `gInitHoverEnemy.c:263` +
   `gInitStrategicDrone.c:198,207,217` Captain 4). The 8 Captain-spawn-dependent tests re-value from the
   Captain's draws at stream positions 160-163 (`1897196941, 1426734117, -1255478782, 720049936`) through the
   `gInitStrategicDrone` formulas. The 12 raster digests + `PeriodicParticleEmitterTests` count need the retail
   frame order from 1.
3. **HK prop angle draws are unmodeled.** `gSpawnSceneNode.c:301-323` draws for negative yaw/roll/pitch; HK
   reaches the angle branch on 44 of 151 type-0x60 records (`MapObjectRegistry` prop census), CONFT on 0. Any
   HK-based golden that changes needs those draws modeled. No shipped record has a negative scale byte (the
   `:334` branch is unreachable on disc).
4. **Interleaving regression through the production path** (acceptance bullet 2): a weapon draw must shift the
   next CSAC-spawner value; it must fail with separate instances restored.

Verified load-path solution to re-apply once 1 lands (implemented + measured this attempt, then reverted):
one `RetailRandom` per level — settable `MechWorld.Random`; `LevelScene` hands `_weaponRandom` to the walker
world, the `CsacUnitSpawner` ctor (`random:`) and `SkyCaptainSystem.Random` (`PurchasePadSystem` already
inherits the spawner instance). Split `SkyCaptainSystem.SpawnFromRecords` into `PrepareFromRecords`
(record/team/strategy selection, no draws) + `CompleteSpawn` (the 4 draws + Target + spawner configure); call
`PrepareFromRecords` early in `EnableObjectives` and `CompleteSpawn` right after
`PurchasePadSystem.LoadFromMission` (the Captain is the last draw-bearing load request); move the
`ExtraRadialRecipients` target registration to after `CompleteSpawn` and gate `droneTeam` on `Record`.
