## Problem

The model walk drops type-8 parts. Retail also returns false for these parts, but only after submitting a Gouraud disc when the centre passes clipping. Returning an ordinary textured face would draw the wrong primitive.

## Evidence

- PS1 `b0b3084`, `src/game/renderer-scene/gDrawModelInstanceParts.c:78-89,130-142` selects the width table, instance depth bias and part mask. `gPrepareModelPart` (`func_80015B68`), `src/game/renderer-scene/gPrepareModelPart.c:195-203`, sends the projected vertex at byte 4, packed words +4/+8, count at +2, width indexed by byte 8, bias and angle zero to `gEmitGouraudDisc` (`func_8001484C`).
- `src/game/renderer-scene/gEmitGouraudDisc.c:100-158` and `tests/host/leaf_runtime_harness.c:1591-1615,1647-1657`, `test_gouraud_disc`, `@leaf 8001484C`, pin the packet contract. The general part harness `tests/host/harness.c:604` uses a no-op emitter in `tests/host/stubs.c:92-95`; its return value alone cannot prove submission.
- PA/CONFT.MIS (5,013,504 bytes), Cobj 51 at 0x16EDC4, 3DQL part 4 (zero-based): `0B 08 08 00 22 80 80 80 00 20 20 20`. Vertex 34 exists in 4DVL 1; width 0 in 3DRL 1 is 55.
- Port `5dcd5de`, `src/FutureCop.View/LevelScene.cs:6337-6353` queues faces from `src/FutureCop.Render/ModelRender.cs:79-85,121-167,202-214`; there is no type-8 side effect. `src/FutureCop.View/BeamGeometry.cs:1752-1779` already builds the fan. `git grep -nE '^P [^ ]+ 8 ' -- tests/golden/render.vectors` is empty. `git grep -n 'EmitGouraudDisc' -- tests` hits `Kind59GlowActorTests.cs` only, not a model producer.

## Task

Route masked type-8 model parts through the existing disc emitter and scene packet queue, preserving part order, frame width selection and the instance flag-8 bias rule. Keep the ordinary face result false. This is independent of glow actors and of animating the input colours.

## Acceptance

- Drive the loaded model through `QueueModel` with group zero enabled and vertex 34 projected in front. At frame time zero verify centre/rim colours from the packed words, count 8 before clamping, scale 55, angle zero and depth minus bias. Require the additive mode packet and fan at the real draw consumer (`src/FutureCop.View/LevelScene.cs:6081-6098`), no duplicate face. Give Kai the reproducible view for a visual check of the centred disc and its fading rim.
- Check masked group, clip bit 0, nonpositive depth key, and both bias states. Transfer the host count controls: depth 0x100, scale 4, bias 0x10 gives key 0xF0 and eight triangles for count 8, four for count 4. Do not use the harness's planned trig samples as retail coordinates.
- Run the C suite and managed regressions. Disabling only model submission must fail while direct emitter tests still pass. Restore byte-identically, rebuild and pass.

## Status

Open — pkg 1228 (2026-12-24): implemented in `21a5239` (masked type-8 parts routed through
`GlowNodeGeometry.EmitGouraudDisc` in `QueueModel`; ordinary face result stays false). Host count
controls transferred; qemu `unit-movers` goldens and C `leaf_runtime` 551 checks green;
submission-disabled mutation red (2 failed) and restored byte-identically. Full retail at `5c4baf8`:
Assets 5773/0/0, Gpu 179/0/0. Remaining: Kai's visual check of the centred disc and fading rim
(`Type8ModelDiscSubmissionTests` drives the real `QueueModel`/`Render` path; no shipped-mission
symptom inferred from archive membership).

Review deviations recorded 2026-12-24 (independent final review at `9a3782b`):

- **Depth bias unwired (discs and faces).** Retail subtracts the instance depth bias for face types
  3-6 and passes it on for 7/8 (`gPrepareModelPart.c`), and `gInitModelInstance.c:88-94` sets flag
  bit 3 only for option `0x8000`, so retail normally biases by 0x100. No production caller passes
  `instanceFlags` today, so the port's sort key against other geometry is off by 0x100 for the disc
  submission and for faces (the face half predates this package). Only 225 of 7059 shipped
  Cact/Csac records carry the flag; the kind-15 projectile carrying Cobj 51 passes options 0.
  Full fix (pass the real instance flag and apply it to both) would move raster goldens and is not
  part of pkg 1228.
- **Duplicated model walk.** `QueueModel` no longer calls `ModelRender.WalkTextured`; only
  `WireframeScene` does, so the C walk goldens no longer cover the level scene's loop. Sharing one
  loop is follow-up work.
