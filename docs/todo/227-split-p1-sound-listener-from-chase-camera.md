## Problem

In a rendered split frame the two halves of the port's listener pair come from different angles. Player 2
reads `SecondChaseCamera.CameraYaw`, i.e. that view's `gCamera+0x20`; player 1 reads `_lastCameraAngle`,
which `Render`/`RenderSplit` derive from the *orbit* `LevelCamera` yaw of the pass (30 degrees by default,
plus the preset offset and the hit shake, converted to 4096-step units). Retail fills both records from the
same field of each view: `gRunGameFrameLoop.c:151` selects the slot's own view record into `gCamera`, and
`:156`/`:162` then read `*(s32 *)(camera + 0x20)` of that record - listener *i* always carries view *i*'s
camera yaw.

The position half diverges the same way. Retail stores the player entity position (`*cursor + 0x50`) in
`D_800A1920[i].position`; once a frame has been rendered the port stores the camera `Eye` of the pass
(`LevelScene.cs:241`, `:3495`) instead. Those positions are the two distance legs of `func_800458E8`, so
the port attenuates from the camera rather than from the player.

Audible consequence: turning player 1's chase camera - which the retail camera update does every frame in
play - does not move player 1's pan, while turning the orbit camera of the drawn view does. Player 2 is not
affected; its source is already the C-exact one.

This is the pre-existing listener choice of todo 85 ("defaults to the active view's camera eye and last
rendered camera yaw", `LevelScene.cs:221-228`). Todo 222 added only the player 2 side, whose fallback angle
is `SecondChaseCamera.CameraYaw`. No todo carries the player 1 side.

## Evidence

C, `src/game/boot-frontend/gRunGameFrameLoop.c:143-168` - one loop pass per live slot of `D_8009FA58`
(the three register declarations elided, inline comments added, the rest verbatim):

```c
        do {
            ...
            if (*cursor == 0) {
                break;
            }
            gSelectViewRecord((s32)*(s8 *)(*(u8 **)(*cursor + 0xAC) + 0xAC));     /* :151 view of this slot */
            position = gFocusPositions[0];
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
            work++;
            cursor++;
        } while (work < 2);
```

`gSelectViewRecord` is the per-slot switch of `gCamera` (`gSelectViewRecord.c:31`
`gCamera = gFindInstanceById(id);`, and its doc at `:26-27` "each region pass starts here, so this is the
switch between the two players' views"), so the two `+0x20` reads come from two different camera records.
`work` is the record index, so `D_800A1920[0]` is player 1's pair and `D_800A1920[1]` is player 2's.

C, `src/game/boot-frontend/gSetPositionAngleEntry.c:36-40` - what the record holds:

```c
    for (i = 0; i < 3; i++) {
        gPositionAngleTable[index].position[i] = position[i];
    }
    angle = (angle + 0x1000) % 0x1000;
    gPositionAngleTable[index].angle = angle;
```

The second argument (`camera + 0x7C`) is unused in the reference, so the record is position
(`+0x50`/`+0x54`/`+0x58` of the entity) plus the normalized camera yaw at `+0xC`.

Readers: `gComputeSpatialSoundPan.c:43` and `:45` rotate each listener's delta by
`D_800A1920[0].angle` / `D_800A1920[1].angle`; `gComputeSpatialSoundAttenuation.c:96-97` (case 1),
`:132-133` and `:140-141` (case 2) measure against `gPositionAngleTable[0]`/`[2]` and the second record's
`[0]`/`[2]`, i.e. against x and z of the stored positions.

Port:

- `src/FutureCop.View/LevelScene.cs:239-246` - player 1:

```csharp
    private (int X, int Z, int Angle) DefaultSoundListener()
    {
        var (x, _, z) = _hasEye ? Eye : (MechWorld.X, MechWorld.Y, MechWorld.Z);
        int angle = _hasEye
            ? _lastCameraAngle
            : ChaseCamera.HasCamera ? NormalizeListenerAngle(ChaseCamera.CameraYaw) : _lastCameraAngle;
        return (x, z, angle);
    }
```

  so the `gCamera+0x20` source is used only *before* the first `Render`; after it, the orbit yaw wins.
- `src/FutureCop.View/LevelScene.cs:248-252` - player 2, the C-exact form:
  `SecondChaseCamera.HasCamera ? NormalizeListenerAngle(SecondChaseCamera.CameraYaw) : 0` with
  `second.X, second.Z`.
- `src/FutureCop.View/LevelScene.cs:3480-3483` - where `RenderPassBody` overwrites the player 1 angle:

```csharp
        // The listener yaw of positional SFX (D_800A1920[0].angle): the active view's camera yaw in
        // 4096-step units (gSetPositionAngleEntry.c stores (angle + 0x1000) % 0x1000).
        _lastCameraAngle = unchecked((int)Math.Round(effective.Yaw * 4096.0 / 360.0)) & 0xFFF;
        _hasEye = true;
```

  `effective` is the caller's `LevelCamera` after `ResolvePreset()` and `ApplyCameraShake` (`:3473-3477`),
  an orbit yaw in degrees, not `ChaseCamera.CameraYaw`.
- `src/FutureCop.View/LevelScene.cs:3495` - `Eye = eye`, the camera eye of the pass (`:3485-3494`), which
  `DefaultSoundListener` then hands to the mixer as the listener position.
- `src/FutureCop.View/LevelScene.cs:3394-3397` - `RenderSplit` runs player 1's pass with
  `ChaseCamera` and player 2's with `SecondChaseCamera`, then restores player 1's view state, so after a
  rendered split frame the live pair is (player 1 eye + orbit yaw, player 2 position + chase yaw).
- `src/FutureCop.Game/ChaseCameraState.cs:121` - `CameraYaw` is documented as `gCamera->yaw` at `+0x20`
  and is written by `SetCameraRotation` (`:368-375`), i.e. it is the retail field the C reads.
- `tests/FutureCop.Assets.Tests/SplitWorldSoundTests.cs:382` -
  `SplitFrameChangingOnlySecondPlayerYawUpdatesPanPerRetailArithmeticWithUnchangedVolume` drives
  `AdvanceSplitFrame` and never calls `RenderSplit`, so player 1 there runs on the pre-render fallback
  (`ChaseCamera.CameraYaw`) and the rendered path is untested.

## Task

1. Take player 1's listener angle from `ChaseCamera.CameraYaw` (normalized like
   `gSetPositionAngleEntry.c:39`) whenever that camera exists, in the solo and the split frame, and keep
   `_lastCameraAngle` only as the pre-render fallback.
2. Take player 1's listener position from the player entity `+0x50`/`+0x58` - the same source player 2
   already uses - instead of from the rendered `Eye`.
3. Correct the doc comments that promise the eye and the rendered camera yaw (`LevelScene.cs:221-228`), and
   the `RenderSplit` remark at `:3372-3377` if it names the listener.

## Acceptance

- A test that renders a split frame (`RenderSplit`, as `SplitScreenViewTests` already does) and then plays a
  positional world sound asserts player 1's pan equals the split pan an independent reimplementation of
  `gComputeSpatialSoundPan.c:43-48` gives for `ChaseCamera.CameraYaw` as the first yaw and
  `SecondChaseCamera.CameraYaw` as the second, with the two player entity positions as the listeners - the
  form `IndependentRetailSplitPan` of `SplitWorldSoundTests.cs:256` already has.
- Mutation: making player 1 read `_lastCameraAngle` again in the rendered path turns that test red; restore
  byte-identically and rebuild.
- A test asserts player 1's listener x/z are the player entity position (e.g. a source placed so the
  camera eye and the player position fall on different sides of a different attenuated volume), and a
  mutation that restores the `Eye` source turns it red.
- The pre-render fallback stays C-exact (the existing `SplitWorldSoundTests` split tests keep passing
  unchanged), and the assets suite (plus the Gpu suite if the render path is touched) is green with
  0 failed and 0 skipped.

## Open

- Retail's `gCamera+0x20` is the field the drawn view matrix is built from as well (`:156-158` feeds the
  same record the renderer consumes), while the port keeps the drawn view on the caller's orbit
  `LevelCamera`. Aligning only the listener leaves the port with two camera angles for one view; whether the
  drawn view should also be driven from `ChaseCamera.CameraYaw` is a design question for the camera work,
  not settled here.
- `gFocusPositions[0]` (`:152-158`) replaces the player position with the focus entity's when the solo mode
  sets it. The port has no focus-position path (`git grep -n gFocusPositions -- src` is empty), so that
  variant of the position source (Task bullet 2) is not ported; whether that mode exists in the shipped
  missions is not confirmed.
- The `SoundListener`/`SecondSoundListener` overrides are public seams and one test
  (`PositionalWorldSoundTests.cs:352`) sets its own; the alignment must not change the meaning of those
  overrides.
