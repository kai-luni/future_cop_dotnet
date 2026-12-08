## Problem

Retail keeps a per-view ground anchor table (`D_800A3190`) that the camera fills each frame by
projecting the view direction onto the entity's height. The port substitutes the player unit's
own X/Z for that anchor. Everything that measures against a view anchor — the spawn distance gate,
the projectile/grid view centre and the cell-window origin — therefore uses the player's feet
instead of the point the camera is looking at, which differs as soon as the view is pitched or the
player stands on raised ground.

## Status

Open (partial — camera producer, per-frame table update, and cell-window origin landed; spawn distance
gate `ViewGroundAnchors()` remains on the player-position stand-in due to out-of-scope tests).

Delivered:
- Attempt 1 landed `CameraGroundAnchor.Project` and `CameraGroundAnchorTable` in
  `src/FutureCop.Game/CameraGroundAnchor.cs` with 27 instruction-pinned tests in
  `tests/FutureCop.Assets.Tests/CameraGroundAnchorTests.cs`.
- Attempt 2 landed the retail chase-camera producer (`ChaseCameraState.PlaceAtSpawn`,
  `ChaseCameraState.StepTransform`, `ComputeBoomDistance`, `gComputeCameraEye`, `gSetCameraRotation`,
  `gSetCameraPosition`, `gSpringFollowHeight`, `gEaseAngleShortest`, `gTestCameraSightLine`) in
  `src/FutureCop.Game/ChaseCameraState.cs`, plus per-view camera ownership (`ChaseCamera` for P1,
  `SecondChaseCamera` for P2) and per-player per-frame `CameraGroundAnchorTable` updates in
  `src/FutureCop.View/LevelSceneCamera.cs` and `src/FutureCop.View/LevelScene.cs`
  (`AttachWalker`, `AttachSecondPlayer`, `RunEntityWorldTick`).
- Wired `LevelScene.Render` (`CellWindowOrigin`) to consume `(ViewGroundAnchorTable[0].CellZ,
  ViewGroundAnchorTable[0].CellX)` whenever `ChaseCamera.HasCamera` is true (keeping the
  `pivotWorld` stand-in only before `AttachWalker`).
- Added 3 production-path tests in `tests/FutureCop.Assets.Tests/CameraGroundAnchorTests.cs`
  (`AdvanceSoloFrameUpdatesCameraRecordAndProjectedAnchorOnPitchedAndRaisedView`,
  `RenderCellWindowOriginUsesProjectedAnchorInsteadOfPlayerPosition`,
  `AdvanceSplitFrameUpdatesSecondPlayerAnchorFromItsOwnCamera`), each verified by a mutation
  (skip `StepTransform`, restore `pivotWorld` in `CellWindowOrigin`, reuse P1's camera for P2).

## Open

Remaining unproven part of Acceptance:
- Prove the wiring: move the player onto raised ground and drive one production frame, then assert
  the spawn distance gate and the cell-window origin use the projected anchor and not the player's
  X/Z — a mutation that restores `(player.X, player.Z)` must fail the test.
  - Note: the cell-window origin consumer is wired and proven; `LevelScene.ViewGroundAnchors()`
    (used by `LevelEnemyFire`, `LevelWeapons`, and `LevelSceneDeferredSpawns`) still returns
    `(player.X, player.Z)` because switching it to `ViewGroundAnchorTable.ReadAll()` breaks three
    existing tests outside this task's `allowed_paths` that assert exact `0x1FFFF` boundaries
    around `(player.X, player.Z)`:
    1. `tests/FutureCop.Assets.Tests/DeferredSpawnStreamingTests.cs:401-438` (`RetailConftScene_SecondPlayerAnchorRescuesDormantAndLiveNodesInSplitScreen`, places `owner` at `p2.X + 0x1FFFF, p2.Z`),
    2. `tests/FutureCop.Assets.Tests/DeferredSpawnStreamingTests.cs:478-506` (`RetailConftScene_GroundAnchorUsesZeroHeightEvenWhenWalkerIsElevated`, snapshots `anchor` before `Walker.Y = 0x20000` and expects `owner` at `(anchor.X, 0x1FFFF, anchor.Z)` to stay within `0x1FFFF` after `AdvanceSoloFrame`),
    3. `tests/FutureCop.Assets.Tests/SkyCaptainProjectileTests.cs:33-90` (`ProductionPath_CaptainAcquiresPlayerAndFiresWithinBoundedFrames`, parks `walker` at `drone.Body.Pos[0] + 0x8000` at airborne `drone.Body.Pos[1]` and asserts `fire.MuzzleEffects` is non-empty).

## Evidence

- C: `src/game/gpu-2d-hud/gUpdateCameraAnchor.c:47,94` (`func_80066C9C`) selects the view record,
  loads the camera matrix, computes `v = |obj->unk54|` (the entity height) and the eye difference,
  scales it with the reciprocal of half the camera rate word `+0x74`, then writes
  `gViewGroundAnchors[index].first = cam[0x84] - FMUL(a3, cam[0x78])` and
  `.second = cam[0x7C] - FMUL(a3, cam[0x70])` (`:152-180`), followed by the coarse cell origin
  `(first >> 17) - 2` / `(second >> 17) - 2` into `D_8009F834` and the `gSampleCellWindow` call.
  It runs once per player per frame through `func_80026E5C`
  (`src/game/boot-frontend/gUpdateViewAnchorsOnScratchpad.c`).
- C: `src/game/gpu-2d-hud/gGetViewGroundAnchor.c:56-64` (`func_80069580`) copies `D_800A3190[index]`
  into an `(x, 0, z)` triple; its callers are `func_8003E984` (spawn creation), `func_8003F6E4`
  (scene pass centre), `func_8003FF7C` (deferred streaming, entries 0 and 1) and `func_8005BDE4`.
- C host: `tests/host/leaf_hundred_a_harness.c:831`, marker `@leaf 80069580`, covers the reader
  (ground-plane X/Z, Y forced to zero). There is no `@leaf 80066C9C` in `tests/host`, so the
  projection itself must be taken from the C body — the inline block at `:152-180` is the exact
  arithmetic, and the `FMUL`/`FMULU` macros are at `:45-46`.
- Port: `src/FutureCop.View/LevelScene.cs:160-172` — `ViewGroundAnchors()` returns
  `(walker.X, walker.Z)` (and the second player's), documented as "the port's views follow their
  player, the same stand-in the cell window origin uses". `src/FutureCop.Render/CellWindow.cs:17-18`
  documents the origin as `(look-at >> 17) - 2` but receives the same stand-in from the caller.
  `git grep -nE '80066C9C|80069580|D_800A3190' -- src tests` finds only those two comments and no
  implementation; the board has no entry for this (grep for `D_800A3190`, `GroundAnchor` and
  `ground anchor` under `docs/todo` is empty).

## Task

Port the anchor projection: from the active camera's eye (`+0x7C/+0x84`), its view-direction words
(`+0x70/+0x78`), the rate word (`+0x74`) and the entity height (`|+0x54|`), compute the pair with
the retail `FMUL`/`FMULU` rounding, store it per view including the `(>> 17) - 2` cell origin, and
feed the existing anchor consumers from that table instead of the player position. Keep the reader
`gGetViewGroundAnchor` semantics (Y forced to zero).

## Acceptance

- Reproduce the `@leaf 80069580` reader vectors and add projection cases with a non-zero pitch and
  a non-zero entity height; assert the exact pair, including the sign handling for both branches of
  the rate word (`rate <= 0` negates the `FMULU` result).
- Prove the wiring: move the player onto raised ground and drive one production frame, then assert
  the spawn distance gate and the cell-window origin use the projected anchor and not the player's
  X/Z — a mutation that restores `(player.X, player.Z)` must fail the test.
- The base fails: it never computes the projected pair, so both consumers keep reading the player
  position.

## Findings (attempt 1, from the instruction listing and the disc bytes)

The Evidence bullets above describe the C body; two prose points do not survive the instructions
(`asm/us/main.s:101094-101240`, same words in `SLUS_007.39` at file offset `vaddr - 0x80010800`):

- `v` is not `|unk54|`. `80066CE8-80066CF8` is `negu d,t; sra m,d,31; and m,m,d; addu v,m,t`, which
  yields `t` when `t < 0` and `0` otherwise (`INT_MIN` wraps to `0` as well). The C body at
  `gUpdateCameraAnchor.c:113-115` is faithful; only the comment is wrong. `+0x54` is the entity
  position's y word (the port's `PlayerUnit.WorldY`, `PlayerUnit.cs:102`; retail writer
  `gInitObjectFromDef.c:391`: `gQuerySurfaceHeight(obj + 0x50, a) + (def->unk3A << 4)`), so the
  anchor plane is `y = 0` for anything above zero and follows the entity down below zero.
- Axis order: `first = eye(+0x84) - FMUL(a3, +0x78)` is the z component and
  `second = eye(+0x7C) - FMUL(a3, +0x70)` the x component (`+0x7C/+0x80/+0x84` is the
  `gSetCameraPosition` eye triple, `gSetCameraPosition.c:53-54`). The reader listing at
  `80069590-800695A4` stores `pair+4 -> dest+0`, `0 -> dest+4`, `pair+0 -> dest+8`, so
  `gGetViewGroundAnchor` returns `(x = second, 0, z = first)` and the port's `(X, Z)` is
  `(Second, First)`. `gSampleCellWindow` gets `arg0 = (first >> 17) - 2` (cell z) and
  `arg1 = (second >> 17) - 2` (cell x), matching `CellWindow.Sample(cellZ, cellX)`.
- Camera words: `+0x58/+0x64/+0x70` are the three 16.16 rows of the transposed rotation that
  `gBuildViewMatrix` writes (`gBuildViewMatrix.c`), so `+0x70..+0x78` is the camera's back-axis in
  world space (the axis `gUpdateChaseCamera.c:513` zooms along). With `a3 = dy * 0x10000 / rate`
  the pair is the eye ray along that axis intersected with the plane `y = v`.
- Sign handling: `dy = eyeY - v`; `dy > 0` negates the `FMULU` result when `rate <= 0`, the
  `blez` half uses `v - eyeY` and negates when `rate > 0` (`80066D00-80066DB0`). `FMULU` is the
  unsigned 64-bit product shifted right by 16 and cut to 32 bits; `FMUL` is the signed product
  shifted right by 16 (toward negative infinity) and cut to 32 bits.
- Zero denominator: the divisor is `|rate| >> 1` (`negu`/`sra 1`), so `rate in {-1, 0, 1}` leaves
  it at zero and the retail reaches its `break 7` guard (`80066D44` or `80066D8C`) before any store.
  That is a CPU exception, not a value; the port throws `DivideByZeroException` for that input.
  `rate = INT_MIN` divides by `0xC0000000`, the reciprocal is `0` and the anchor is the eye.

Test oracle: the 18 vectors in `CameraGroundAnchorTests.RetailVectors` were produced by executing
the retail instruction words themselves (a scratch MIPS interpreter in the ignored
`obj/anchor-probe/probe.py`, `python3 obj/anchor-probe/probe.py build/disc/files/SLUS_007.39`:
synthetic `*gCamera` record, entity, `D_800A3190`, `D_8009F834`; the three `jal` targets stubbed to
`jr $ra`, `gSampleCellWindow`'s `a0/a1` recorded). `RetailInstructionWordsMatchThePortedListing`
pins 34 disc words (clamp, divisor and guard, both multiplies, shifts, stores, reader) so a
different executable fails the suite.

Mutation evidence (focused run, each reverted afterwards, file restored byte-identical):

| Mutation | Result |
| --- | --- |
| flip the rate sign on the `dy > 0` half | 14 failed / 13 passed |
| swap `AxisX` and `AxisZ` in the pair | 15 failed / 12 passed |
| `v = Math.Abs(unk54)` (the prose claim) | 18 failed / 9 passed |
| `FMUL` rounding toward zero | 4 failed / 23 passed |
| none (landed slice) | 0 failed / 27 passed |

## Handoff to the camera-producer worker

Call site (shared scene paths, not edited in attempt 1): replace the body of
`LevelScene.ViewGroundAnchors()` (`LevelScene.cs:166-172`) with `table.ReadAll()` from one
`CameraGroundAnchorTable(players)` updated once per frame for each view, after the view's camera
transform for that frame is final. `LevelSceneDeferredSpawns.CurrentViewGroundAnchors`,
`LevelEnemyFire.ViewGroundAnchors` and `LevelWeapons.ViewGroundAnchors` then follow without edits.

Fields with a production writer in the port:

- `height54`: `PlayerUnit.WorldY` of the player the view follows (index 0 = first player, index 1 =
  second player; `func_800271A4` calls `func_80026E5C` with `gp+0x844` for index 0 and
  `D_8009FA5C` for index 1, each gated on that player's frame flag).
- Storage and reader: `CameraGroundAnchorTable.Update/Read/ReadAll`.

Fields that still lack a production writer (do not fake them):

- `CameraGroundAnchorCamera.AxisX/AxisY/AxisZ` (`+0x70/+0x74/+0x78`): row 2 of the transposed
  rotation built by `gSetCameraRotation(yaw, pitch, 0)` for the view. The port has `ChaseCameraState`
  (preset, zone gate, shake) but no `gComputeCameraEye`/`gTestCameraSightLine` transform
  (`gUpdateChaseCamera.c:430-513`), and the renderer's orbit angles are not the retail yaw/pitch
  pair; they must not be used as the producer.
- `EyeX/EyeY/EyeZ` (`+0x7C/+0x80/+0x84`): the position `gSetCameraPosition` publishes after
  `gComputeCameraEye`, the `axis70 * (zoom << 7)` step and the shake jitter
  (`gUpdateChaseCamera.c:509-533`). Zoom and offset must be in the eye before the projection runs.
- Per-view selection: `gSelectViewRecord(sub->unkAC)` re-points `gCamera` to the player's own view
  record before the words are read, so view 1 must be projected from the second player's camera
  record, not the first player's. `gPlacePlayerViews` (`80056634`) and `gInitPlayerUnit`
  (`800573A4`) are the initial producers of those records.

## Proposed proofs for the real frame wiring (acceptance bullet 2)

1. Scene-level: put the player on raised ground (walker `Y > 0x1FFFF`, as in
   `DeferredSpawnStreamingTests.RetailConftScene_GroundAnchorUsesZeroHeightEvenWhenWalkerIsElevated`),
   drive one production frame with a pitched view, and assert `CurrentViewGroundAnchors[0]` equals
   `CameraGroundAnchor.Project(cameraOfFrame, player.WorldY).ToXZ()` and differs from
   `(player.X, player.Z)`; restoring `(walker.X, walker.Z)` in `ViewGroundAnchors()` must fail it.
2. Cell window: assert the origin handed to `CellWindow.Sample` is `(pair.CellZ, pair.CellX)` of
   the same frame, and that a mutation feeding `(player.X >> 17) - 2` fails.
3. Second view: with two players, assert view 1 is projected from the second player's camera record
   and `WorldY`, and that swapping the two records fails.
4. Ordering: assert the table update runs after the camera transform and before the spawn distance
   gate / scene pass / deferred streaming read it in the same frame.
