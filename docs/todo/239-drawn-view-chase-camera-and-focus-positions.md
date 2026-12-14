## Problem

Todo 227 (retired in `0b2cd05`) split the listener pair of a rendered split frame onto each view's own
camera record and proved it on the production path. Three residuals were left, one per drawn-view source.
The first two are open items of this board:

1. Retail's `gCamera+0x20` is the field the drawn view matrix is built from as well (`:156-158` feeds the
   same record the renderer consumes), while the port keeps the drawn view on the caller's orbit
   `LevelCamera`. Aligning only the listener leaves the port with two camera angles for one view; whether the
   drawn view should also be driven from `ChaseCamera.CameraYaw` is a design question for the camera work,
   not settled here.
2. `gFocusPositions[0]` (`:152-158`) replaces the player position with the focus entity's when the solo mode
   sets it. The port has no focus-position path (`git grep -n gFocusPositions -- src` is empty), so that
   variant of the position source (Task bullet 2) is not ported; whether that mode exists in the shipped
   missions is not confirmed.

The third residual is a constraint on any such change, carried here because todo 227 is gone:

3. The `SoundListener`/`SecondSoundListener` overrides are public seams and one test
   (`PositionalWorldSoundTests.cs:352`) sets its own; the alignment must not change the meaning of those
   overrides.

## Evidence

C, `src/game/boot-frontend/gRunGameFrameLoop.c:151-164` - one loop pass per live slot; `:156-158` is the
record the renderer consumes and `:152-158` the focus branch (`:160-163` is the player branch) (the three
register declarations and the loop head elided, the rest verbatim):

```c
            gSelectViewRecord((s32)*(s8 *)(*(u8 **)(*cursor + 0xAC) + 0xAC));     /* :151 view of this slot */
            position = gFocusPositions[0];                                       /* :152 */
            if (position != 0) {
                position += 0x50;                                                /* :154 the focus entity's position */
                camera = (u8 *)gCamera;
                angle = *(s32 *)(camera + 0x20);                                 /* :156 this slot's camera yaw */
                camera += 0x7C;
                gSetPositionAngleEntry((s32 *)position, (s32)camera, angle, work);
            } else {
                position = *cursor + 0x50;                                       /* :160 the player entity's position */
                camera = (u8 *)gCamera;
                angle = *(s32 *)(camera + 0x20);                                 /* :162 this slot's camera yaw */
                camera += 0x7C;
                gSetPositionAngleEntry((s32 *)position, (s32)camera, angle, work);
            }
```

C, the writer of the pointer (`D_8009F9A0`), so the focus state is reachable and not a hypothetical:
`src/game/gameplay-ai/gHandleCameraOverrideMsg.c` defines `#define current gFocusPositions` (`:33`) and
assigns it in messages 2 and 6 (`:104` `if (!(self->animflags & 0x40)) { current = self; barrier(); }`) and
clears it in message 5 (`:130` `if (current == self) { current = 0; barrier(); }`) and on release (`:126`).
Other readers of the same global: `gComputeCameraEye.c:120`, `gCullActiveEntitiesSplit.c:86-88`,
`gStepGameplayFrameTime.c:84`, `gRunSoloSessionFrame.c:196`, `gPlacePlayerViews.c:95-97`,
`gUpdatePlayerFormAndMotion.c:179`, `:253-259` (the entity is retired there).

Port, `src/FutureCop.View/LevelScene.cs:3556-3557` (`RenderPassBody`) - the drawn view is built from the
caller's `LevelCamera` after `ResolvePreset()` and the view's chase shake, an orbit yaw in degrees:

```csharp
        var effective = ApplyCameraShake(camera.ResolvePreset(), chase);
        var view = ViewTransform.Turn(effective.Yaw, effective.Elevation, _mechCx, _mechCy, _mechCz, effective.Distance);
```

Port, `src/FutureCop.View/LevelScene.cs:3559-3562` - the same orbit yaw in 4096-step units; since todo 227
reaches the listener record only as the pre-render fallback:

```csharp
        // The yaw of the drawn view in 4096-step units (gSetPositionAngleEntry.c:39 stores
        // (angle + 0x1000) % 0x1000). It reaches the listener record only as the pre-chase-camera
        // fallback: D_800A1920[0].angle is the view record's own yaw (gRunGameFrameLoop.c:160-163).
        _lastCameraAngle = unchecked((int)Math.Round(effective.Yaw * 4096.0 / 360.0)) & 0xFFF;
```

Port, `src/FutureCop.View/LevelScene.cs:3438` (`RenderSplit`) passes the two caller cameras
(`:3452` `RenderPass(first, null, firstPass, ChaseCamera)`) and restores player 1's view state (`:3455`), so
after a rendered split frame the port's two halves still come from the two orbit `LevelCamera`s.

Port, `src/FutureCop.Game/ChaseCameraState.cs:121` - `CameraYaw` is `gCamera->yaw` at `+0x20`, written by
`SetCameraRotation` (`:374` `CameraYaw = yaw;`), i.e. the retail field `:156`/`:162` read.

Port, the focus path: `git grep -n gFocusPositions -- src` is empty at this base; the only mention is the
comment at `src/FutureCop.View/LevelScene.cs:1554` ("the focus override D_8009F9A0 is not modelled").

Port, `src/FutureCop.View/LevelScene.cs:227-234` - the two public listener override seams of residual 3.

## Task

1. Take the yaw of the drawn view of a pass from that view's own chase-camera record
   (`ChaseCamera.CameraYaw`, retail `gCamera+0x20` of `gRunGameFrameLoop.c:156-158`) instead of from the
   caller's orbit `LevelCamera`, so the drawn matrix and the listener record of one view read one angle in
   the solo and in the split frame. Keep the code comment truthful about what the caller's `LevelCamera`
   still supplies (preset offset, elevation, distance) and do not claim retail fields the C does not show.
2. Port the focus-position variant of `gRunGameFrameLoop.c:152-158`: while `D_8009F9A0` is set, the listener
   record position of slot *i* is the focus entity's `+0x50`, not the player entity's; with the pointer clear
   the player source of `:160` stays. The state is entered and left by
   `gHandleCameraOverrideMsg.c:104`/`:126`/`:130`, so port that take/drop path (or report it as a blocker
   with the C evidence) rather than modelling a flag nothing sets.
3. Keep the drawn eye of the pass consistent with the same global: `gComputeCameraEye.c:120` reads
   `D_8009F9A0` too, so the listener position and the rendered eye must not disagree about which entity the
   view follows.
4. Leave the `SoundListener`/`SecondSoundListener` overrides (`LevelScene.cs:227-234`) meaning what they mean
   today: an override still wins over both sources (residual 3).

## Acceptance

- A test that renders a frame through the production path (`Render`, and `RenderSplit` as
  `SplitScreenViewTests` already does) with a `ChaseCamera` whose `CameraYaw` differs from the orbit preset
  yaw asserts that the drawn view follows `CameraYaw` and that the listener yaw of the same view equals it -
  one angle per view. Mutation: making the drawn view read the orbit `LevelCamera` yaw again turns it red.
- A test with the focus entity set asserts that the listener x/z of both slots are the focus entity's
  `+0x50` and that clearing it restores the player entity position. Mutation: restoring the player source
  while the focus entity is set turns it red.
- A test asserts that a `SoundListener` override still wins with the focus entity set and with a chase
  camera present (the seam of residual 3 keeps its meaning).
- Restore byte-identically after each mutation, rebuild, and report the assets suite and the Gpu suite
  (the drawn view and the eye change) with 0 failed and 0 skipped.

## Status

Partial: task 2, 3 and 4 are ported and proven, task 1 (the drawn-view yaw source) is **not**
delivered - it re-frames every pinned render and the board forbids mass re-pinning. The measured
fallout and the shape of the patch are in `Open`; the change itself is one yaw source in
`RenderPassBody`.

## Implementation

- **Task 2, the focus state and its transitions.** `LevelScene.CameraOverrideFocus` is `D_8009F9A0`
  (`gFocusPositions[0]`); `LevelScene.SetCameraOverrideFocus(message, self, animFlags)` is the
  focus path of `gHandleCameraOverrideMsg` (func_80039C58): message 2 takes `self` unless
  `animflags & 0x40` (`gHandleCameraOverrideMsg.c:104`), message 6 takes or releases on that bit
  (`:120-127`), message 5 clears only the owning pointer (`:130`). `animflags` is an argument because
  the port has no `obj+0xE0` field.
- **Task 2, the position source.** `LevelScene.FocusOrPlayerPosition` feeds both
  `DefaultSoundListener` and `DefaultSecondSoundListener`: while the global is set both slots take
  `focus.GroundPosition` (`obj+0x50`/`+0x58`), otherwise the player entity of that slot
  (`gRunGameFrameLoop.c:152-158` against `:160-163`). The yaw stays the slot's own view record
  (`gCamera+0x20`, `:156`/`:162`).
- **Task 3, the eye.** In `RenderPassBody` the eye keeps its boom and moves its base onto the same
  entity (`gUpdateChaseCamera.c:275-281` takes the focus position, `gComputeCameraEye.c:117-124`
  drops the offset vector). The base keeps the pass's y because the port's entity surface publishes
  the `+0x50`/`+0x58` pair only.
- **Task 4, the seams.** `ActiveSoundListener`/`ActiveSecondSoundListener` are the one resolution the
  mixer calls (`PlayWorldSound`, the mover channel hooks) and the tests read, so an override still
  wins over the chase camera and over the focus entity.
- **Tests**, `tests/FutureCop.Assets.Tests/CameraOverrideFocusTests.cs`:
  `FocusEntityTakesBothListenerRecordsAndTheDrawnEyeAndClearingRestoresThePlayers` (split scene on the
  production spawn/frame path, both listener records, the drawn eye, the mixer of a real world
  one-shot, then message 5 restoring the players),
  `SoundListenerOverrideWinsOverTheFocusEntityAndTheChaseCamera` and
  `FocusTakesAndDropsFollowTheCameraOverrideMessages`.
- **Mutations** (each turned the named test red, source restored byte-identically to
  sha256 `180f0852f831f318aa2724e071022a4e2dc45a54baf90a4bf53b77f7c67d16dc` and rebuilt with
  `dotnet test`): M1 player position source only -> 2 red; M2 eye base only -> 1 red; M3 override
  ignored -> 1 red; M4 message 2 without the `0x40` gate -> 1 red.

## Open

- **Task 1, the drawn-view yaw source.** Applying it (drawn yaw = `ChaseCamera.CameraYaw` in degrees
  while `ChaseCameraState.HasCamera` is set, the caller's orbit yaw only as the pre-record fallback,
  and `_lastCameraAngle` from the same value) turns 29 of 4947 assets tests red: the pinned render
  digests and tuples of `LevelSceneRasterGoldenTests` (17), `PeriodicParticleEmitterTests` (4),
  `SplitScreenViewTests` (5), `DeferredScenePropTests` (1), `CsacUnitHeadingTests` (1) and
  `MenuFlowCameraPresetTests` (1). The cause is the whole-frame re-projection: at the CONFT spawn the
  live record carries `CameraYaw = 0` while the caller's orbit yaw is 30 degrees, so every drawn cell
  of every pass moves and no per-pixel attribution is possible. The measured run was
  `Failed 29, Passed 4918, Skipped 0`, exit 1. Deliberately not re-pinned: a follow-up task must
  decide between the re-pin (with the restore-the-yaw-source proof the raster golden docs use for
  earlier re-pins) and a different composition of the orbit and the recorded yaw.
- **The take path has no ported producer.** `EntityTypeDispatch.ResolveHandler` maps type 80 to
  `EntityHandlerKind.CameraOverride`, but no port class runs func_80039C58: a type-80 Cact/Csac
  record is spawned as a generic `SpawnedCsacUnit`, so no shipped mission sets the global.
  `SetCameraOverrideFocus` is the message path that handler will call; porting the handler itself
  (messages 2/5/6 over `func_80050E0C`/`func_80050D14`, both live as `RailPathMover`) is still open.
- The cull (`gCullActiveEntitiesSplit.c:86-88`), the chase camera's own override arm
  (`gUpdateChaseCamera.c:275-281`) and the scene-pass centre (`gRunViewScenePasses.c:80-84`) do not
  read the global yet.
