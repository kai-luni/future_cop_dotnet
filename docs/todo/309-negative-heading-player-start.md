## Problem

Two-player Crime War cannot enter four shipped missions from the menu: M3A, OV,
M1A1 and M4A1. The first player has a negative spawn heading, and the port
rejects it before the second player is created. Two-player Precinct Assault HK
fails at the same first-player gate. This is a load-time port divergence, not a
claim that the complete missions or a retail playthrough have been verified.

## Evidence

- At package base `80d974194737fe251f2778e1af804f1bf99079d3`, a temporary
  Retail-required probe selected each row via `MenuFlow`, unlocked all through
  `FrontEndListFlag`, confirmed both setup and loadout players, and inspected
  `Scene`/`Level` or the actual error writer. Crime War starts: M2C, M3B, UN,
  LAX1. It stays in Loadout with `Level == null` and `Cannot load mission ...:
  Actor <id> has no supported WALK spawn record` for M3A (18), OV (19), M1A1
  (1), M4A1 (288); PA/HK likewise fails for actor 12. The four Crime War
  successes now have a persistent `MenuFlowTests` production-path test with
  both player bodies; the temporary diagnostic probe was removed. HK is a
  Precinct Assault comparison, not a ninth Crime War row.
- The disc's class-1 `TCAt` records followed by matching `LSRa` records have
  signed little-endian headings at file offsets below. Offsets are archive byte
  offsets; both IDs and values were read from the actual extracted disc, not
  constructed fixtures:

  | Mission | actor ID: heading offset = signed value (player 1; player 2) |
  | --- | --- |
  | CW/M2C.MIS | 11: 0x1d255c = 3072; 432: 0x1d67f8 = 3072 |
  | CW/M3A.MIS | 18: 0x1ae950 = -4096; 346: 0x1b4368 = -4096 |
  | CW/M3B.MIS | 18: 0x1e1100 = 2048; 211: 0x1e7454 = 2048 |
  | CW/OV.MIS | 19: 0x1e43a0 = -1024; 52: 0x1e4464 = -1024 |
  | CW/M1A1.MIS | 1: 0x1c760c = -3072; 303: 0x1ca6fc = -3072 |
  | CW/UN.MIS | 2: 0x1bc248 = 1536; 53: 0x1bc308 = 1536 |
  | CW/LAX1.MIS | 28: 0x1c0d9c = 0; 154: 0x1c0f00 = 0 |
  | CW/M4A1.MIS | 288: 0x1e4b04 = -2048; 1: 0x1e6aa8 = -2048 |
  | PA/HK.MIS | 12: 0x1ab360 = -3072; 16: 0x1ab448 = -1024 |

- Port `MisFile.cs:43-77` reads the signed halfword at record +0x24;
  `MenuFlow.cs:818-861` calls `EnableMechMovement` before
  `EnableSecondPlayer`, catches the error and remains in Loadout.
  `LevelScene.cs:447-456,3103-3144` calls `MechSpawn.CreateWalker` for each
  player, and `MechSpawn.cs:13-16` rejected all negative headings (pre-fix
  line numbers; commit `f572915` rewrote `CreateWalker`).
- Retail `gLoadActorChunk.c:88-167` resolves actor data and dispatches creation;
  `gHandlePlayerEntityMsg.c:70-127` message 2 calls `gInitPlayerUnit`.
  `gInitPlayerUnit.c:148-251` registers the player, calls
  `gResetActorAndPlaceView` and later resets compound animation.
  `gResetActorAndPlaceView.c:209-219` negates negative heading and sets state
  +0xAD/+0x2FD to 1 instead of rejecting it; nonnegative values select 0.
  `gResetCompoundEntityAnimation.c:127-142` chooses clip 0xD and morph state
  0x10000 for state +0xAD == 1, versus clip 0 and 0 for 0. The C supports
  this negative-heading initialization; no retail device execution was done.
  Retail `gRunScreenModule.c:65-92` and `gRunGameFrameLoop.c:126-134` cover
  player-count geometry and frame dispatch, not menu handoff resets.

## Task

Trace the complete original negative-heading spawn/form initialization and
implement it for both player slots through the existing shared player spawn
and frame transport, without forcing WALK or changing the shipped records.
The later HK/Precinct Assault sibling must reuse that same shared player
initialization and two-player frame transport rather than a separate HK fix.
Trace animation, transform bounds, placement and initial controls from retail;
this census does not prescribe an incomplete implementation.

## Acceptance

- Through the actual two-player Crime War menu/loadout path, M3A, OV, M1A1 and
  M4A1 each reach Scene with both player records and C-matching initial form,
  heading, animation and placement. Also exercise HK through the actual
  two-player Precinct Assault path with both of its negative-heading records.
- Preserve M2C, M3B, UN and LAX1 start and existing WALK behavior; cover both
  slots and one subsequent real frame. Compare original C and disc fields,
  use a meaningful targeted regression mutation, and do not manufacture
  player state or accept a throw as a success.
- Kai's actual two-player playtest, full Retail suite and asset-free CI remain
  separate evidence; no such results are claimed here.

## Status

- **Producing symbols** (identity-basis fix, commit `f572915`, 2026-12-20):
  - `FutureCop.Game.Mech.MechSpawn.CreateWalker` and
    `FutureCop.Game.Mech.MechSpawn.ResetCompoundState`
    (`src/FutureCop.Game/Mech/MechSpawn.cs:13-54,61-116`): accepts negative
    spawn headings (`spawn.Heading < 0`), negates the stored 12-bit heading,
    sets `Form = 1` (`+0xAD`), `Request = 1` (`+0x2FD`), `Progress = 0x10000`
    (`+0xBC`), `LiftHeight = 0x1000` (`+0xF2`), starts clip `0xD` on
    `MechBody.Track` and clip `1` on `MechBody.CompanionTrack`, and computes
    footprint/bounds/contact radius via `MechPlayer.MorphBounds(body,
    body.Progress)` (`MechSpawn.cs:114`), keeping nonnegative headings in
    WALK (`Form = 0`, clip `0`, `Progress = 0`, `LiftHeight = 0`). The reset
    no longer builds the basis via `MechWalker.BuildBasis`: retail binds the
    body instance with the identity matrix (`gInitPlayerUnit.c:172` ->
    `gInitEntityBase.c:143` -> `gBindModelInstanceWithMatrix.c:55-64`,
    `D_8009AA38` 0x10000 diagonal read from the disc) with the spawn position
    as translation, and nothing rotates entity +0x2C before the reset
    (`gInitPlayerUnit.c:192-250`), so `CreateWalker` sets an identity basis
    before the reset (`MechSpawn.cs:47-48`) and the facing axis after it
    (`MechSpawn.cs:50-52`). The reset transforms the four footprint corners
    through that matrix and stores them at state +0x10C
    (`gResetCompoundEntityAnimation.c:142` ->
    `gUpdateMorphBounds.c:106,129-130`), which `gTestFootprintEdges.c:54,76`
    reads back as the previous corners for the wall rays;
    `ResetCompoundState` no longer calls `BuildBasis` or writes the facing
    axis.
  - `FutureCop.View.LevelScene.ResetWalkerForRespawn(walker, actor, unit)`
    (`src/FutureCop.View/LevelScene.cs:3290-3296`): copies the unit's
    checkpoint position into the walker before the reset, matching
    `gRespawnPlayerEntity.c:138` before the reset of `:177`; both respawn
    hooks pass the unit (`LevelScene.cs:3072-3078,3129`). A respawn now
    keeps the facing axis from before death, as retail does (the first 309
    implementation recomputed it from the heading).
  - `FutureCop.Assets.Tests.MenuFlowTests.CooperativeShippedMissionsWithSupportedSpawnsReachBothPlayers`
    (`tests/FutureCop.Assets.Tests/MenuFlowTests.cs:247`) and
    `MenuFlowTests.NegativeHeadingShippedMissionsStartBothPlayersInRetailHoverState`
    (`MenuFlowTests.cs:294`): exercise `M2C`, `M3B`, `UN`, `LAX1`, `M3A`,
    `OV`, `M1A1`, `M4A1` through 2P Crime War and `HK` through 2P Precinct
    Assault, checking both player slots against disc `MisFile` records,
    initial form/heading/clips/lift/bounds, one split frame
    (`MenuFlow.Advance`), split rendering, and `PA/HK.MIS` respawn. The fix
    added an identity-basis check and a stored-corners check against an
    independently computed unrotated transform (`IdentityWallTestCorners`)
    for all nine missions of this todo (`MenuFlowTests.cs:426-447`), plus
    the HK respawn checkpoint/corners check (`MenuFlowTests.cs:368-375`).
- **Measured filtered checks** (retail environment, as recorded with fix
  commit `f572915`; not re-run for this documentation update):
  - Baseline at `8ea3208` (todo 309 implementation `0902711`): the five
    affected classes `rc 1`, `Failed: 32, Passed: 182, Skipped: 0`.
  - Final after `--no-incremental` build `rc 0`: the five classes together
    `rc 0`, `Failed: 0, Passed: 214, Skipped: 0` (`SplitScreenViewTests`
    0/20/0, `LevelSceneRasterGoldenTests` 0/39/0,
    `PeriodicParticleEmitterTests` 0/71/0, `MuzzleEffectGeometryTests` 0/8/0,
    `MenuFlowTests` 0/76/0); related classes 0/2517/0.
  - **32 re-pinned CONFT expectations** (52 occurrences across
    `LevelSceneRasterGoldenTests`, `PeriodicParticleEmitterTests` and
    `SplitScreenViewTests`; frame-0 and all OVMP digests untouched). Cause,
    C-justified: pre-309 `CreateWalker` left the stored corners at zero, so
    the first wall test cast each corner ray from the world origin
    (`gTestFootprintEdges.c:54,76`) and pushed the CONFT walker +0x24000 in
    X (468 units by frame 3; P2 snapped from heading 0x800 to 0x808); the
    recorded goldens contained that phantom push, and zeroing only that
    history gives back every old value. Count changes: changed pixels in
    the chase view 47 -> 49 (`LevelSceneRasterGoldenTests.cs:546-549`,
    `PeriodicParticleEmitterTests.cs:796-797`); distinct point-tile keys
    65 -> 60 with 5 tie groups (3,2,2,2,2)
    (`PeriodicParticleEmitterTests.cs:1552-1557`); solo chase-view tile
    packets (259,187,4) -> (262,187,4) (`SplitScreenViewTests.cs:439`);
    `SplitScreenViewTests.SoloAndSplitDrawTheListenerYaw`
    (`SplitScreenViewTests.cs:53-64`) now really spawns P2 at 0x800 and
    turns it 3 frames with P2's Right key through `MenuFlow.Advance`;
    `MuzzleEffectGeometryTests` starts the walker 0x1C00 beside the turret
    (was 0x2000, `MuzzleEffectGeometryTests.cs:285`), landing on the same
    ledge Y 12288 with the turret firing on tick 10 (offsets 0x1800-0x1C00
    all pass).
  - **Mutations** (each build `rc 0`, restored byte-identical, final
    `--no-incremental` rebuild green): M1 drop heading negation ->
    `MenuFlowTests` 1/75/0 `rc 1`
    (`NegativeHeadingShippedMissionsStartBothPlayersInRetailHoverState`);
    M2 `BuildBasis` instead of identity at spawn -> 2/74/0 `rc 1`; M3 drop
    the respawn checkpoint copy -> 1/75/0 `rc 1`; M4 zero the stored corners
    at spawn -> five classes 33/181/0 `rc 1`.
- **Remaining open items / unverified scope:**
  - Kai's actual two-player live playtest of `M3A`, `OV`, `M1A1`, `M4A1`
    and `PA/HK.MIS`; the full unfiltered Retail suite at the merged head
    (left to the integration lead); asset-free CI run.
  - `gRespawnPlayerEntity.c:140-144` (contact-centre and companion-part
    transforms) is still not ported on respawn — outside this fix.
  - No C harness compares the corner-history values directly; the identity
    transform is derived from the GTE code plus the disc constant
    `D_8009AA38`.
  - `MisFile.ReadPlayerActors` does not read the preferred-slot byte
    (`tACT +0x27`), so `CW/M4A1.MIS` assigns player slots in archive order
    (`288`, `1`) rather than preferred slot (`1`, `0`), both carrying
    heading `-2048`.
