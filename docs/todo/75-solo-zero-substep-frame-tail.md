## Problem

On a solo frame that produces no locomotion substep, `LevelScene.RunEntityWorldTick` takes the
`inputOnly` path and leaves before the per-frame tail: the pickup contact update, the recoil decay and
the chase-camera step do not run. On the frames that do run, the recoil decay is fed
`legacyDelta = TicksPerFrame * frames`, a locomotion-substep delta, while the original decays the aim
once per update with the frame delta.

## Evidence

- `src/FutureCop.View/LevelScene.cs:1281` — `inputOnly = soloFrameDelta.HasValue && steps == 0` gates
  the block at `:1283-1299`, which holds `_weapons?.AdvanceShots`, `AdvanceBeams`, the pickup update
  (`:1297`) and `AdvanceRecoil(legacyDelta)` (`:1298`).
- `src/FutureCop.View/LevelScene.cs:1309` — `if (inputOnly) return result;` skips `ChaseCamera.Step`
  at `:1314`.
- `src/FutureCop.View/LevelScene.cs:1282` — `legacyDelta = RetailClock.TicksPerFrame * frames`, i.e.
  derived from the substep count, never from the frame delta.
- PS1 reference `src/game/gameplay-ai/gUpdatePlayerEntity.c:287` — `gSlewEntityAim(object->unkDC, arg1)`
  runs on every update with the frame delta, the same value `:290` hands to `gWeaponSlotInput`.
- `src/game/gameplay-ai/gUpdatePlayerEntity.c:292` — `gUpdateChaseCamera(object, arg1, s4)` likewise
  runs every update, not only on frames with a locomotion substep.
- Found by the `fc-opus-expert` review of PR #35 (finding 2) as a pre-existing deviation; no test
  covers it today. Todo 70 fixed the same class of bug for the weapon tick only.

## Task

- Feed the recoil decay the frame delta on the solo path, the same value the weapon tick receives, and
  keep the legacy preview clock unchanged.
- Run the per-frame tail (pickup contact, chase camera) on zero-substep solo frames too, unless the C
  code shows the call is bound to a substep; in that case document the reason at the call site.
- Add regression tests in the style of `SoloPlayerCadenceTests` that drive `LevelScene.AdvanceSoloFrame`
  with locomotion substeps held at zero.

## Acceptance

- A test drives `AdvanceSoloFrame` over at least 60 frames with zero locomotion substeps and asserts
  that the recoil decays by the frame delta on every frame, that the pickup contact is evaluated every
  frame and that the chase camera advances every frame.
- Restoring `AdvanceRecoil(legacyDelta)` or re-adding the zero-substep skip for the pickup/camera calls
  turns the test red (RED proof in the report).
- `FC_REQUIRE_RETAIL=1 dotnet test tests/FutureCop.Assets.Tests` green, no new skips.

## Open

- Which C function stands for the port's pickup update: `func_8002FF6C` is
  `gApplyRotatingPropProximityEffect`, an entity contact handler, while the port comment at
  `LevelScene.cs:1296` names it as the per-frame pickup pass. Confirm the binding before changing the
  call site.
