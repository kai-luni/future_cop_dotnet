## Problem

Two pre-existing, non-blocking chase-camera gaps noted by the independent FCPR review of PR #90
(round 3, finding F1 follow-ups); both existed before PR #90:

- **N1 — preset-placement camera path not ported.** Retail's `gUpdateChaseCamera` cuts to a
  preset-placed camera while a form change runs: a non-zero `info->lock` selects preset 17
  (`gUpdateChaseCamera.c:263-264`), and the non-zero-mode branch calls `gFindClearCameraPreset`
  (`:265-268`) with the placement committed through `gPlaceCameraFromPreset` (`:297`, under
  `selected > 0`). The port's `ChaseCameraState.StepTransform`
  (`src/FutureCop.Game/ChaseCameraState.cs`) has no equivalent of that branch. In Crime War,
  while a form change is running (`info+0xC0`, the port's `MechBody.Lock`), retail cuts to a
  random clear preset 9..16. A non-zero lock word at `+0xA0` would select preset 17, but what
  writes that word is not traced.
- **N2 — spawn eye y taken before the +0x200 lift.** Retail places the spawn eye at the
  `gGetGroundHeight` y (`gResetActorAndPlaceView.c:250`), before the `+0x200` lift added later
  in `gInitPlayerUnit` (`gInitPlayerUnit.c:216`; `gResetActorAndPlaceView` is called at
  `gInitPlayerUnit.c:192`). `PlaceAtSpawn` receives `body.Y` with the lift already applied,
  which also seeds `FollowHeight`. First-frame only: the first `StepTransform` overwrites the eye.

Related citation debt: the C citation `gPlaceCameraFromPreset.c:79-81` refers to the unported
preset-placement path. The `PlaceAtSpawn` doc comment carried it at review time
(`ChaseCameraState.cs:293`); the PR #90 round-3 fix removed it there because `PlaceAtSpawn`
looks up `ViewPresetTable` directly and never claimed that path. The `StepTransform` doc
comment still carries it (`src/FutureCop.Game/ChaseCameraState.cs:321`).

## Evidence

- `gUpdateChaseCamera.c:263-268` (`info->lock != 0` → `info->selected = 17`; mode branch →
  `info->selected = gFindClearCameraPreset(object)`), `:297`
  (`gPlaceCameraFromPreset(object, selected, &local.out, 1)` under `if (selected > 0)`).
- `gFindClearCameraPreset.c` (`func_80056870`): returns a free preset slot 9..16, starting at a
  random slot (`func_80019668() & 7) + 9`, up to 8 tries, wrapping 16 -> 9; confirmed in its
  `@par Confirmed` / `@par Environment path` blocks.
- `gPlaceCameraFromPreset.c:79-82`: passes `object->info->unkA8` and `object->info->unkBC` as
  `gComputeCameraEye`'s offset and `arg8` height bias.
- `gResetActorAndPlaceView.c:250` (`arg1->position.y = gGetGroundHeight(&arg1->position, 0, 0, 0)`)
  vs `gInitPlayerUnit.c:216` (`obj->pos.y = gQuerySurfaceHeight(&obj->pos, ground) + 0x200`).
- Reviewer measurement (PR #90 round 3): both gaps are first-frame state only — a render before
  the first camera step (and P2's spawn ground anchor via `AttachSecondPlayer` →
  `UpdateCameraGroundAnchors`) — and the first `StepTransform` overwrites the eye. On the
  PA/HK.MIS hover spawn the height-bias term alone moves the eye by about 9.7k units
  (>9,000 asserted in `RecordDrivenDrawnViewTests.SplitHoverMorphAndHoverSpawnPassProgressHeightBiasForBothPlayers`
  Part B); the N2 y term is smaller and unmeasured.

## Acceptance

- N1: trace what writes the `+0xA0` lock word first, then port the `selected > 0` branch of
  `gUpdateChaseCamera.c:263-299` (`gFindClearCameraPreset` random clear preset 9..16 while
  `MechBody.Lock != 0` in a non-zero mode; preset 17 on a non-zero `+0xA0` word) into
  `ChaseCameraState.StepTransform`, and reword the `gPlaceCameraFromPreset.c:79-81` citation at
  `src/FutureCop.Game/ChaseCameraState.cs:321` once the path exists. Pin with a regression test
  and mutation proof.
- N2: place the spawn eye at the pre-lift ground height (`gResetActorAndPlaceView.c:250`) —
  pass the pre-lift y to `PlaceAtSpawn` or apply the lift after placement — so the spawn eye and
  the seeded `FollowHeight` match retail's first frame. Pin with a regression test and mutation
  proof.

## Open

- What writes the `+0xA0` lock word that selects preset 17 is not traced.
- Whether the Crime War form-change cut (preset 9..16) actually fires on shipped missions is not
  measured; no disc-side census exists for it.
- The exact first-frame y delta of N2 on shipped spawn points is unmeasured.
