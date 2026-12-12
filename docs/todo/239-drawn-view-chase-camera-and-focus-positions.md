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
