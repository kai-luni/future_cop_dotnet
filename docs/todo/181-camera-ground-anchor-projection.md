## Problem

Retail keeps a per-view ground anchor table (`D_800A3190`) that the camera fills each frame by
projecting the view direction onto the entity's height. The port substitutes the player unit's
own X/Z for that anchor. Everything that measures against a view anchor — the spawn distance gate,
the projectile/grid view centre and the cell-window origin — therefore uses the player's feet
instead of the point the camera is looking at, which differs as soon as the view is pitched or the
player stands on raised ground.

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
