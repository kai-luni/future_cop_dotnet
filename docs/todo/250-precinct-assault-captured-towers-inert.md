## Problem

In Precinct Assault the towers can now be captured, but after capture they look wrong and neither
turn nor fire. Kai's playtest of PR #67 (head `2738172`), 2026-12-13: "man kann tuerme in precinct
assault jetzt einnehmen, aber sie sehen komisch aus und schiessen/drehen sich nicht".

This is a new symptom after the package-1212b deliveries, distinct from todo 120 (paused corner
turrets that could not be activated) and todo 36 (turrets not erected).

## Evidence

- Playtest report above; map CONFT (Precinct Assault). Which object Kai captured (record id, type,
  cell) and what "looks wrong" means (model, texture, pose, missing parts) is not recorded yet.
- Leads, none proven to be the cause:
  - Type-0x24 outposts are capturable. `CaptureObjective.TryCapture` (CaptureObjective.cs:316-358)
    follows `8002D1A0.c:197-212`: it sets team, mode and the +0x92/+0x93 counters and mirrors them
    onto the child part (`ChildPart`, built through the gInitType11Entity mode-0x24 branch,
    CaptureObjective.cs:250-255). PR #67 todo 230 now draws the +0x92/+0x93 UV offset, and todo
    229 ported the entry-pass opcodes and the radar +0x23.
  - PR #67 todo 228 now loads, ticks and draws the animated type-11 actors that were skipped
    before. Todo 120 (Implementation) names 16 CONFT type-11 records (models 28/29) in the corner
    compounds. Todo 102's findings (`Type11AttackKeyTests`) say retail type 11 installs no attack
    slot (`gHandleType11EntityMessages.c:60-100`).
  - The type-8 linked turret family (`LinkedTurretPlacement`) is the one that turns and fires
    (`TurretFireDeliveryTests`).
- A turret that neither turns nor fires after capture may be retail behaviour for that family.
  It is a defect only if retail shows a different result for the same object and trigger.

## Task

Identify the captured object from the disc data (record offset, type, model, child part) and
compare its capture result in retail and in the port: model and texture (UV offset) after capture,
the turning and firing path, and which C function would drive them. Fix only proven deviations,
with production-path tests. If retail behaves the same, record the C evidence and close this todo.

## Acceptance

- The captured tower family is named with its record offset(s) and C evidence for its capture,
  draw and (if any) attack path.
- Each visible deviation after capture (look, turning, firing) is either fixed with a
  production-path regression that is proven red without the fix, or proven to match the original.
- The full retail Assets and Gpu suites pass.

## Implementation

The captured object is the type-0x24 outpost pair: 32 `Csac` records of `PA/CONFT.MIS` (ids 13, 40,
41, 42, 44, 46, 61, 112, 113, 118, 119, 148, 165, 181, 209, 216, 265..280), all with the aRSL pair
`Cobj` 31 (the platform, the outpost object itself, `record.Model(0)`) and `Cobj` 32 (the shaft, the
type-11 child part at `obj+0x104`, `record.Model(1)`). Nothing in the state block differs between
them except the two angles, so one family and one symptom.

- **State block (tACT body) of every record.** `+0x04` = 0x24 (kind), `+0x20` = 0x65 (slot),
  `+0x14` = 0x00110148 (flags), `+0x18` = 500 (health), `+0x1C` = 0 (neutral team),
  `+0x38` = 0x0000/0x0200/0x0400/0x0600/0x0800/0x0A00/0x0C00/0x0E00 (heading), `+0x3A` = 0 (lift),
  `+0x3C` = 0x0999, `+0x3E` = 0x1800, `+0x40` = 0x07 (state flags), `+0x44` = 0 (child slope flag),
  `+0x46` = 0x0000..0x0E00 (child angle), `+0x48..+0x4D` = `01 02 01 02 3C 00` (teams, marks,
  steps), `+0x4E` = 0x0400 (reach word). Capture, its counters and its UV shift were already ported
  (todos 229/230) and are unchanged.
- **Look — fixed.** Retail spawns the child part from the record and places it at the record
  position with the yaw-only basis of tACT `+0x46` (`gInitType11Entity.c:139-148,170-180`; `+0x44` bit 0
  is clear in all 32), then moves the outpost object onto that part's vertex 0
  (`gTransformPartVertex`, func_80017668, `gInitObjectFromDef.c:386`) and keeps the tACT `+0x38`
  heading matrix (`:364-369`). Part 0 is the low byte of 4DGI word 9, so for model 32 it is vertex
  24 = (0, 510, 0): the platform (model 31, y 15..255) belongs 510 units above the shaft origin,
  i.e. on top of the shaft. The port drew both models unrotated at the record origin
  (the pre-250 draw block at `LevelScene.cs:4324-4345` of the base commit, "both at the outpost
  position, unrotated like pickups"), which left
  the platform at ground level inside the shaft — the reported "sieht komisch aus".
  `CaptureObjective` now keeps tACT `+0x38`/`+0x46` and derives both poses in `SpawnPoses(Model?)`;
  `LevelScene` draws each half with its own matrix.
- **Turning — retail-inert, port matches.** Message 6 is `gUpdatePropTick` (func_8002CC30,
  `8002D664.c:139-140`). `obj+0xEC` **and** `obj+0xF2` are the tACT `+0x38` heading
  (`8002C584.c:364-369`), so the spawn yaw equals the heading; `obj+0xDF` becomes `0x19` — fixed
  target `0x10`, pitch `8`, steering `1`, no spin (`:357-363,371-378`) — which sends the tick to the fixed
  target at `obj+0xB8` (`gUpdatePropTick.c:183-186`) and skips the 1500-tick own search (`:192`).
  That pair is cleared at spawn (`80060668` slot `+0x18`/`+0x1C`) and never written, so the fallback
  aim is the heading the yaw already has: no angle changes, no matrix rebuild, at any speed 11.
  Capture (`8002D1A0.c:197-212`) writes teams, `+0xA6`, `+0xDE`, the counters and `+0x24` bit 0
  only. The port's type-0x24 message 6 returns 0 and reproduces that outcome.
- **Firing — retail-inert, port matches.** The `obj+0xA0` slot is installed from tACT `+0x24`
  unconditionally (`8002C584.c:393`, func_80060668): key 3, flag word `0x0206`, search mode 3,
  target class 4, filter value 10, range word `0x1800`, cone words `0x1000`, retry rate `0x20`. Key 3
  is a loaded definition (type 2, `+0x02` = 0x4E20), so both scheduler gates pass
  (`80060238.c:169-176` needs type != 0 and `+0x20` != 0; bit `0x100` of the flag word is clear),
  the timeline raises `+0x22` after 601 ticks, and acquisition then runs func_800600E8 →
  func_8004E80C with type 4, i.e. compare candidate `+0x18` against 10 (`gFindTargetEntity.c:130`).
  Teams are 0/1/2 — the capture writes 1 and 2 (`8002D1A0.c:197-200`) — so nothing matches, the
  target stays null and func_80060238 returns before func_8005F6E8. No fire in retail.
- **Latent, not a shipped effect.** Message 6 (the `+0xC` command queue opcodes 0x29..0x2D and any
  later acquisition) is still not ported for type 0x24; no shipped script sends to these record ids.
  The pair's height uses the port's capture-point ground query (`LevelGround.Height`, `LevelScene.cs:698`)
  instead of `gQuerySurfaceHeight(-1) + lift`, a pre-existing offset that moves both halves alike.

## Status

Implemented and proven on branch `task/1216-250`.

- **Bullet 1 — met.** Family, record ids, models and C functions are named in `## Implementation`
  (capture `8002D1A0`, spawn `8002C584` + `8002DC94`, draw `8002ACB4`, tick `8002CC30`, attack
  `80060668`/`80060238`/`800600E8`/`8004E80C`).
- **Bullet 2 — met.** The look deviation is fixed with
  `OutpostPlacementTests.ConftOutpost_DrawsThePlatformOnTheChildPartVertex_UnderTheAuthoredYaws`,
  which drives the production `LevelScene.Render` stream and compares against the independent C
  transcription `LinkedTurretTrackingTests.Ps1` (gBuildRotationMatrix, func_80010750/80010234): the
  platform is emitted at the shaft's part-0 vertex under the `+0x38` heading, the shaft at the record
  position under `+0x46`, and the pre-250 flat placement is absent. Reverting the `LevelScene` hunk
  turns it RED at the first platform-triangle assertion (and `EntityUvOffsetTests.ConftOutpostCapture_...`,
  which now derives the same two matrices, from 11/11 to 10/11); restoring it returns both to green.
  The turning and firing halves are the retail-inert outcome above, with the shipped census in
  `OutpostPlacementTests.ConftOutpost_ShippedDataHasNothingToTurnToOrFireAt` (data coverage, not
  executed behaviour).
- **Raster pins re-derived, not weakened.** The two files that contain a drawn type-0x24 outpost pin
  the pixels the fix moves: the three OVMP orbit frame-0 hashes of `LevelSceneRasterGoldenTests` and
  the same control digest in
  `PeriodicParticleEmitterTests.WholeFeatureDisableReproducesThePreTodo180RasterDigests`. Frame 0 of
  that replay draws exactly one outpost (record 270), and every other pin in both files — the
  frame-120 digests, the 5850-pixel UV-seed delta and the chase projection — is unchanged, which is
  what keeps the re-pin to that one object.
- **Bullet 3 — met.** Full retail suites on this head with
  `FC_REQUIRE_RETAIL=1 FC_RETAIL_DISC=<repo>/build/disc/files
  FUTURECOP_MOVIES_DIR=<repo>/build/disc/files/MOVIES`: `FutureCop.Assets.Tests`
  4995 passed / 0 failed / 0 skipped, `FutureCop.Gpu.Tests` 144 passed / 0 failed / 0 skipped.

## Open

- Kai's playtest: the platform should now stand on top of the shaft instead of at ground level, and
  a captured outpost should stay inert (no turning, no firing) like the original. A screenshot is no
  longer needed to name the object.

