Status: OPEN — pkg 1227 delivered (comment-only correction of the camera-override census and the drawn-yaw/focus/eye-focus state; pkg 1227; task/1227-239 85f59ac, merge de9dda1); the Open items below stay open.

## Status (pkg 1227)

Delivered on `task/1227-239` (commit `85f59ac`, merge `de9dda1`): comment-only correction of the
camera-override census and the drawn-yaw/focus/eye-focus state that base already had. It refutes
"never set" for `D_8009F9A0`: `$gp = 0x8009F214` (set at `0x8009659C`), `0x78C($gp) == 0x8009F9A0`,
take `sw $s0, 0x78C($gp)` at `0x80039D7C`, drops `sw $zero` at `0x80039E38` and `0x80039E54` inside
`func_80039C58`, the type-80 (`0x50`) entity handler reached from `func_8002AE54` via
`jtbl_80010E6C` entry `0x4F` (word `0x80010FA8`) -> `0x8002AE80`. gp-relative operands are
unannotated by the disassembler.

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
   (`PositionalWorldSoundTests.cs:355`) sets its own; the alignment must not change the meaning of those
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

## Status (2026-12-21, base cd239d69c22711c6c4d7119d9b3da73d3b042e10, task/1225-239)

PARTIAL (awaiting human playtest). Docs-only re-verification at base
`cd239d69c22711c6c4d7119d9b3da73d3b042e10` on branch `task/1225-239`; the verification
commit changes no src/, tests/ or tools/ file (`git diff --stat <base> -- src tests tools`
is empty). The drawn yaw, shake and focus helper paths remain present; the focus tests still
set focus directly, not through a shipped type-80 producer. The Problem and Evidence excerpts
above are historical pre-change quotes, not current code; current pins are in Open and in the
re-pin table below. Two present-tense claims drifted and are corrected here: the
`PositionalWorldSoundTests.cs` override pin moved `:352` -> `:355` (fixed in Problem and Open),
and `git grep -n gFocusPositions -- src` is no longer empty - it now returns two comment hits,
`src/FutureCop.View/LevelScene.cs:255` and `:324-325`, both comments citing the C global next
to the ported focus helper, not code identifiers.

Retail-required (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, SDK on PATH):
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental -v q`
exited 0 (0 errors). Each row below used `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
--no-build -m:1 --filter "FullyQualifiedName~<name>"` unpiped, with the exit code saved
directly after the command; counts are Failed/Passed/Skipped.

| Filter | Exit | F/P/S |
|---|---:|---:|
| CameraOverrideFocusTests | 0 | 0/3/0 |
| CameraOverrideRetailCensusTests | 0 | 0/2/0 |
| SplitScreenViewTests | 0 | 0/20/0 |
| ChaseCameraShakeRoutingTests | 0 | 0/4/0 |

The census negative is re-verified green at this base: `CameraOverrideRetailCensusTests`
asserts 15 mission archives (table `:14-31`), 6,016 Cact (`:93`), 1,043 Csac (`:94`), 10,977
aligned tACT chunks (`:95`) and no type-80 record (`:113-114`), and loads the 14 gameplay
scenes at initial load (`:104-118`; `CW/FE.MIS` skipped as the frontend archive at `:106`).
These filtered runs do not replace the full Assets/Gpu suites or a visual playtest.

Citation drift re-pinned at this base (old pin -> current pin; every src/ and tests/ line pin
in this todo was re-read at `cd239d6`):

| File (SHA-256 at this base) | Old pin | Current pin |
|---|---|---|
| `src/FutureCop.View/LevelScene.cs` (`5eaf0fa0cf49bea18dbc26952652cff120fca22e2e38aa77a2c12033f01359c1`) | listener overrides `:230`,`:237` | `SoundListener` `:245`, `SecondSoundListener` `:252` |
| same | focus helper `:250-289` (property `:250`, `SetCameraOverrideFocus` `:266-289`, msg-2 `0x40` guard `:273`) | doc `:255-264`, property `:265`, method `:281-304`, guard `:288` (msg-6 `:290-299`, msg-5 clear `:300-302`) |
| same | listener resolution `:297-329` | `DefaultSoundListener` `:312`, `DefaultSecondSoundListener` `:318`, `FocusOrPlayerPosition` `:326-329`, `ActiveSoundListener` `:335`, `ActiveSecondSoundListener` `:343` |
| same | unwired focus readers `:244-248`,`:260-264` | doc comment `:255-264` ("not wired" sentence `:260-263`); `D_8009F9A0` also cited at `:2223-2224` |
| same | `UseOrbitYawForTests` `:4272` | `:4723` |
| same | `DrawnViewYawDegrees` `:4286-4287` | `:4761-4762` |
| same | `DrawnView` `:4300-4318` (axis pair `:4305-4306`, Tx/Ty/Tz `:4314-4316`) | `:4812-4854` (record branch `:4814-4836`, orbit `Turn` `:4838-4839`, axis pair `:4841-4842`, `Project` `:4846-4847`, Tx/Ty/Tz `:4850-4852`); new helpers `DrawnViewElevationDegrees` `:4776`, `DrawnViewBoomDistance` `:4793` |
| same | `Render` `:4327-4331` (solo call `:4330`) | `:4863-4867` (solo `RenderPass` call `:4866`) |
| same | `RenderSplit` `:4402` (calls `:4414`,`:4416`) | `:4938-4954` (calls `:4950`,`:4952`; view-state capture/restore `:4951`,`:4953`) |
| same | `RenderPassBody` `:4534`, per-pass yaw `:4548-4550`, eye base `:4564-4568` | `RenderPass` `:5041` (body call `:5052`), `RenderPassBody` `:5070`, listener yaw `:5087-5089`, record-eye focus branch `:5095-5099`, orbit eye base `:5115-5117` |
| same | `frameDelta` decay forwards `:3690`,`:3700` | `:4038`,`:4050` |
| `src/FutureCop.Game/ChaseCameraState.cs` (`5baa478e514d7a3f1f9fd9ff8b85fc81c8ef73fb91f6841b413b66a91086abba`) | `CameraYaw` `:121` | `:121` unchanged |
| same | shake displacement `:230-240` | `Shake` `:230`, `ShakeOffsets` `:246`, `ShakeAxis64Displacement` `:253`, `ShakeAxis58Displacement` `:262` |
| same | yaw assignment `:461` (historical Evidence `:374`) | `CameraYaw = yaw` at `:600` (`SetCameraRotation` `:594-601`); update/ease region `:458-524` |
| same | decay `:670-672` | `DecayShake` `:809-812` |
| `src/FutureCop.Game/MapObjectRegistry.cs` (`488a4d9bcd9af2ab28133ba7b9abb237bc869ed7c8d685b8ae7c0eb7604a7bd6`, unchanged) | dispatch `:197-225`, type 80 at `:224` | `ResolveHandler` `:197-226`, `80 => EntityHandlerKind.CameraOverride` at `:224` unchanged |
| `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs` | fallback `:42-50`; solo/split yaw `:52-78`; orbit control `:183-192` | `:42-50` unchanged; `:52-86`; arm comment `:445-454` and `UseOrbitYawForTests = true` at `:515` (inside `SoloFrameIsByteIdenticalToTheRecordedBase` `:464-523`) |
| `tests/FutureCop.Assets.Tests/CameraOverrideFocusTests.cs` | `:41-57`,`:66-130`,`:137-163`,`:171-202` | unchanged |
| `tests/FutureCop.Assets.Tests/CameraOverrideRetailCensusTests.cs` | `:14-31`,`:33-97`,`:99-118` | unchanged |
| `tests/FutureCop.Assets.Tests/ChaseCameraShakeRoutingTests.cs` | irregular decay `:181` | `:195-204` (`IrregularFrameDecaysTheShakeByTheFrameDeltaNotByTheLocomotionSubsteps`) |
| `tests/FutureCop.Assets.Tests/PositionalWorldSoundTests.cs` | override set `:352` | `:355` |

The historical Evidence pins `LevelScene.cs:227-234`,`:1554`,`:3438`,`:3452`,`:3455`,
`:3556-3562` and `ChaseCameraState.cs:374` quote the pre-change implementation and no longer
identify code; they are kept as history. The read-only PS1 evidence repo was re-spot-checked
at its HEAD `76bbd148d7ffcbe195079bd9cd1d5aed738f094f`: `gRunGameFrameLoop.c:151-164` (focus
and player arms, the `gCamera+0x20` yaw reads), `gHandleCameraOverrideMsg.c:33`,`:104`,`:126`,
`:130` and `gComputeCameraEye.c:120` (`src/game/gpu-2d-hud/`) all match the citations above;
the assembly-level claims of the earlier Open (`asm/us/main.s`) were not re-verified this pass.

Witness mutation W1 at this base (drawn-yaw arm of the delivered Task-1 path):
`DrawnViewYawDegrees` (`src/FutureCop.View/LevelScene.cs:4761-4762`) was mutated from
`chase.HasCamera && !UseOrbitYawForTests ? -(chase.CameraYaw & 0xFFF) * 360.0 / 4096.0 : resolved.Yaw`
to `resolved.Yaw`, i.e. the drawn view reads the orbit camera yaw again instead of
`ChaseCamera.CameraYaw`. Mutant SHA-256
`ecb0a58248b861e71b2473baeb3bee86a36dcffc10de66420fc162fc7cea97eb`. After
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(exit 0) the `SplitScreenViewTests` filter exited 1, Failed/Passed/Skipped **1/19/0**, the
failing test being `SoloFrameIsByteIdenticalToTheRecordedBase`. Restored with
`git checkout -- src/FutureCop.View/LevelScene.cs`; SHA-256 before mutation and after restore
are byte-identical: `5eaf0fa0cf49bea18dbc26952652cff120fca22e2e38aa77a2c12033f01359c1` /
`5eaf0fa0cf49bea18dbc26952652cff120fca22e2e38aa77a2c12033f01359c1`. After the forced rebuild
(exit 0) all four filters were re-run green - `CameraOverrideFocusTests` 0/3/0,
`CameraOverrideRetailCensusTests` 0/2/0, `SplitScreenViewTests` 0/20/0,
`ChaseCameraShakeRoutingTests` 0/4/0, each exit 0 - with a clean `git status`.

Still open: Kai's interactive window playtest (drawn view yaw and focus positions), a retail
shaken-view screen comparison, full Retail Assets and Gpu verification on the delivery SHA
plus asset-free CI (lead-owned; the assignment prohibited the full suite here), and a
production type-80 take/drop producer (the port has none, so the focus tests call
`SetCameraOverrideFocus` directly; the shipped-data census negative for type 80 is settled,
see Open).

### Earlier status (history)

PARTIAL (awaiting human playtest). Docs-only re-verification at base
`4a190bb1b1a9cc3c43110d746c24c04f0d130178` on branch `task/1222-239`; the verification
commit changes no src/, tests/ or tools/ file. The drawn yaw, shake and focus helper paths
remain present; the focus tests still set focus directly, not through a shipped type-80
producer. The Problem and Evidence excerpts above are historical, not current code. Current
pins and the outstanding limits are in Open.

Citation drift re-pinned at this base: `src/FutureCop.View/LevelScene.cs` gained 5 lines
around `:1703` (SHA-256 `ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b`),
so pins at or below `:1703` are unchanged and pins after it moved +5 (re-pinned in Open).
`ChaseCameraState.cs` and `MapObjectRegistry.cs` pins are unchanged, and no citation in this
todo references the also-changed `tools/FcMainMenu/Program.cs`, `LevelWeapons.cs` or
`LevelEnemyFire.cs`. The read-only PS1 evidence repo was re-spot-checked at `76bbd148`
(its HEAD); `asm/us/main.s:49252` is confirmed as the obj+0xDC flag read.

Retail-required (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, SDK on PATH):
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0
(0 errors). Each row below used `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
--no-build -m:1 --filter FullyQualifiedName~<name>` with the exit code saved directly after the
command; counts are Failed/Passed/Skipped.

| Filter | Exit | F/P/S |
|---|---:|---:|
| PositionalWorldSoundTests | 0 | 0/16/0 |
| SplitScreenViewTests | 0 | 0/20/0 |
| CameraOverrideFocusTests | 0 | 0/3/0 |
| EnvironmentVectorTests | 0 | 0/50/0 |
| ChaseCameraShakeRoutingTests | 0 | 0/4/0 |
| ChaseCameraShakeStreamTests | 0 | 0/4/0 |
| CameraOverrideRetailCensusTests | 0 | 0/2/0 |
| UseOrbitYawForTests | 0 | no tests matched |

`UseOrbitYawForTests` is an internal control property, not a test class; its zero-match exit is
not a pass. `SplitScreenViewTests` exercises it, including the production solo/split yaw test.
These filtered runs do not replace full Assets/Gpu suites or a visual playtest.

Witness M4 re-run at this base: removing only the message-2 `0x40` guard at
`src/FutureCop.View/LevelScene.cs:273` (`if (!release) CameraOverrideFocus = self;` becomes
`CameraOverrideFocus = self;`) produced mutant SHA-256
`c2ba71baf57bb3aa77e1f2a5c96b45b053d7d7ef351e7e52d23eb5a5cd6121e9`. After
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(exit 0) the `CameraOverrideFocusTests` filter exited 1, Failed/Passed/Skipped **1/2/0**, the
failing test being `FocusTakesAndDropsFollowTheCameraOverrideMessages`. Restored with
`git checkout -- src/FutureCop.View/LevelScene.cs`; SHA-256 before mutation and after restore
are byte-identical: `ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b` /
`ea008e5c2017157a5e65b1ecc71744e929330402103de5c5cf4b8245b483b76b`. After the forced rebuild
(exit 0) the same filter exited 0, **0/3/0**, with a clean `git status`.

Still open: Kai's interactive window playtest, a retail shaken-view screen comparison, full
Retail Assets and Gpu verification on the delivery SHA plus asset-free CI (lead-owned; the
assignment prohibited the full suite here), and a production type-80 take/drop producer (the
port has none, so the focus tests call the helper directly).

PARTIAL (awaiting human playtest). Docs-only re-verification at base
`7bcba6b137c1bcf2be8a763082ce01bca64359d2` on branch `task/1219-239`; the verification
commit changes no src/, tests/ or tools/ file. The drawn yaw, shake and focus helper paths
remain present; the focus tests still set focus directly, not through a shipped type-80
producer. The Problem and Evidence excerpts above are historical, not current code. Current
pins and the outstanding limits are in Open.

Retail-required (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, SDK on PATH):
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0
(0 errors). Each row below used `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
--no-build -m:1 --filter FullyQualifiedName~<name>` with the exit code saved directly after the
command; counts are Failed/Passed/Skipped.

| Filter | Exit | F/P/S |
|---|---:|---:|
| PositionalWorldSoundTests | 0 | 0/16/0 |
| SplitScreenViewTests | 0 | 0/20/0 |
| CameraOverrideFocusTests | 0 | 0/3/0 |
| EnvironmentVectorTests | 0 | 0/50/0 |
| ChaseCameraShakeRoutingTests | 0 | 0/4/0 |
| ChaseCameraShakeStreamTests | 0 | 0/4/0 |
| CameraOverrideRetailCensusTests | 0 | 0/2/0 |
| UseOrbitYawForTests | 0 | no tests matched |

`UseOrbitYawForTests` is an internal control property, not a test class; its zero-match exit is
not a pass. `SplitScreenViewTests` exercises it, including the production solo/split yaw test.
These filtered runs do not replace full Assets/Gpu suites or a visual playtest.

Witness M4 re-run at this base: removing only the message-2 `0x40` guard at
`src/FutureCop.View/LevelScene.cs:273` (`if (!release) CameraOverrideFocus = self;` becomes
`CameraOverrideFocus = self;`) produced mutant SHA-256
`698d5c79666caec4dc893ce3817df28b26df44873403e5c2f641806daecf73aa`. After
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-incremental -m:1`
(exit 0) the `CameraOverrideFocusTests` filter exited 1, Failed/Passed/Skipped **1/2/0**, the
failing test being `FocusTakesAndDropsFollowTheCameraOverrideMessages`. Restored with
`git checkout -- src/FutureCop.View/LevelScene.cs`; SHA-256 before mutation and after restore
are byte-identical: `77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6` /
`77d4e4dcbf9359d675cb56e167135ca29829083fbeef27294af618213197c1a6`. After the forced rebuild
(exit 0) the same filter exited 0, **0/3/0**, with a clean `git status`.

Still open: Kai's interactive window playtest, a retail shaken-view screen comparison, full
Retail Assets and Gpu verification on the delivery SHA plus asset-free CI (lead-owned; the
assignment prohibited the full suite here), and a production type-80 take/drop producer (the
port has none, so the focus tests call the helper directly).

PARTIAL (awaiting human playtest). Re-verified production and filtered tests at base
`b4207f1a9496e15ad40f157aca92b670111e00ef`. `dcb3729`, `661b58f`, `68a4869` and `9be8b91`
are ancestors. The drawn yaw, shake and focus helper paths remain present; the focus tests set
focus directly, not through a shipped type-80 producer. The Problem and port excerpts above are
historical, not current code. Current pins and the outstanding limits are in Open.

Retail-required (`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, SDK on PATH):
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exited 0.
Each row below used `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
--no-build -m:1 --filter FullyQualifiedName~<name>`; counts are Failed/Passed/Skipped.

| Filter | Exit | F/P/S |
|---|---:|---:|
| PositionalWorldSoundTests | 0 | 0/16/0 |
| SplitScreenViewTests | 0 | 0/20/0 |
| CameraOverrideFocusTests | 0 | 0/3/0 |
| EnvironmentVectorTests | 0 | 0/50/0 |
| ChaseCameraShakeRoutingTests | 0 | 0/4/0 |
| ChaseCameraShakeStreamTests | 0 | 0/4/0 |
| CameraOverrideRetailCensusTests | 0 | 0/2/0 |
| UseOrbitYawForTests | 0 | no tests matched |

`UseOrbitYawForTests` is an internal control property, not a test class; its zero-match exit is
not a pass. `SplitScreenViewTests` exercises it, including the production solo/split yaw test.
These filtered runs do not replace full Assets/Gpu suites or a visual playtest.

## Implementation

### Task 1: one yaw per live view

- `gDrawViewLayers.c:63-69` selects the player's record and loads its matrix at +0x28.
  `gSetCameraRotation.c:49-53` builds that matrix and stores the same yaw A at +0x20,
  read for the listener at `gRunGameFrameLoop.c:156/162`. Spawn sets heading plus offset
  (`gResetActorAndPlaceView.c:276-284`). On normal updates `gUpdateChaseCamera.c:353,433-438`
  substitutes -1024 for heading when flags & 2 and eases toward heading plus preset yaw;
  :459-490 wraps, chooses the short arc and limits the change before :512 sets rotation.
  `RenderPassBody` therefore uses the pass's own recorded yaw once. The caller still supplies
  preset-adjusted elevation and distance, and resolved orbit yaw **only before** a record exists.
- **Sign:** for zero roll, even with pitch, the right axis of `gBuildRotationMatrix.c:72-77`
  is (cos A, 0, -sin A). `gBuildViewMatrix.c:56` transposes; `gGteLoadRotation.c:34-51`
  takes offsets 0, 12, 24 as the first GTE row. `ViewTransform.Turn` has right row
  (cos θ, 0, sin θ), hence **θ = -A**, converting steps to degrees. The listener keeps A
  modulo 4096. The draft's pitch-free forward/eye argument was wrong: in
  `gComputeCameraEye.c:126-168,169-181`, scale depends on pitch and height, and X/Z are
  base + (rz, rx) minus the rounded scale products with (sin A, cos A). The heading-rotated
  offset cannot generally be omitted.
- **Shake:** `gUpdateChaseCamera.c:512-533` sets rotation before applying zoom and then
  the two eye displacements: `gVectorMulAdd(&local.out, &axis64, random1 << 3, ...)` and
  `gVectorMulAdd(&local.out, &axis58, random2 << 3, ...)`, both 16.16 world direction vectors
  with the signed middle-product rounding of `gVectorMulAdd.c:47-75`. The port keeps the
  recorded pair (`ShakeOffsets`), projects the summed displacement into the viewer rows and
  subtracts it from Tx/Ty/Tz; it does not change A. The charge decays by the same `elapsed`
  the update received (`gUpdateChaseCamera.c:535-540`), which `gUpdatePlayerEntity.c:292`
  forwards from the frame's message-6 payload (`gRunSoloSessionFrame.c:180`,
  `gRunSessionFrame.c:228`, `gHandlePlayerEntityMsg.c:94-95`): the frame delta, not the
  locomotion substeps. This proves yaw, pitch and the fixed-point eye displacement; a retail
  screen capture of a shaken view is still not part of the evidence.

### Task 1: projection attribution

Reproduce the chase pins independently on `9be8b91`: use the same menu sessions, replay and
feature masks, changing only the caller's yaw immediately before drawing to
`-(CameraYaw & 4095) * 360.0 / 4096` (preset 0, no shake). These are port RGB/BGRX
regression digests, not retail screenshots. Conversely, `UseOrbitYawForTests` is the
**orbit-yaw control**: internal to View and visible to Assets.Tests, default false. Only the
tests set it. It restores the old drawn yaw source without resetting the camera, simulation,
listener or RNG. There is no gameplay switch. The complete historical pins remain beside
the new ones (`orbit=true` or the explicit second draw).

| Test group | C fact and changed observation | Control |
|---|---|---|
| LevelSceneRasterGolden | +0x28 follows +0x20. A at spawn/frame 120: CONFT 0/117, OVMP 1024/1178, not caller 30°. This reprojects every layer; the OVMP UV-seed union covers 2721 pixels. | Repeat each feature mask at orbit yaw, including the 5850-pixel UV union. Spawn the pad-sign camera at the original inspection angle; keep bounds. |
| PeriodicParticleEmitter | Same matrix moves projected tiles, not their generator. CONFT: 66 queued, 43 pixels change; translucent overlaps require ordered blends. OVMP exposes 11 tile pixels. | Orbit reproduces old enabled/disabled hashes, 48 changed CONFT pixels and last-tile checks. |
| SplitScreenView | Per-ID selection at :63 matters: P2's A is -2040, not P1's 0. Solo frame 30 uses 0 instead of 30°, changing RGB/BGRX and (packets, faces, cells) to (259,187,4). | Orbit restores both hashes and (265,162,4); independent solo references use each record's -A. Retain half isolation and clipping. |
| MenuFlowCameraPreset | :353,438,459-490 mean preset fallback does not snap A. Drawn row and listener follow the intermediate yaw. | Original eye and matrix equality still required after easing settles. |
| CsacUnitHeading | Spawn :283 supplies yaw, so the front tank inspection uses heading 0x800. | Same front view and distinct cyclic frames; no digest replaced. |
| DeferredSceneProp | Spawn :283 sets A=-1024 for Turn(90°), then 0. | Original model-62 QEMU corner words and projected vertices unchanged. |
| ChaseCameraShakeStream | :512-533 changes eye after rotation. A hit cannot rotate yaw. | Compare with an unhit frame, assert lateral Tx, viewer pitch, listener and repeat draw; no digest replaced. |

### Tasks 2–4 (unchanged)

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

### Task 1 verification

Read-only checkout at `e1d383d`: ran the worktree projects with candidate Compile inputs
and outputs redirected via MSBuild, not an installed commit. All counts below are
passed/failed/skipped, Retail required. The same six original groups pass on `9be8b91`
(0 · 125/0/0); the draft (1 · 96/29/0) goes green restoring
**only** the orbit yaw expression (0 · 125/0/0). Restoring draft SHA-256
`394110ae52c20be499a82cacb2655b2d8b6977ee3f986b4adb0686ad6a20d544` and rebuilding
reproduces 1 · 96/29/0. The parent replay independently reproduced all
25 distinct new SHA-256 pins. No old digest was dropped.

Four tests isolate solo/split sign and slot, pre-record fallback, preset easing and hit
shake. Before and after each mutation, LevelScene.cs SHA-256 was
`7a54d4c8f980c826dfeb40ac69078bb51b37908a858a311fa8e19dd857f7bcc7`.
Each arm and each restoration rebuilt via dotnet test.

| Mutation | Mutant SHA-256 prefix | Exit · P/F/S | Restore exit · P/F/S |
|---|---|---|---|
| Orbit yaw instead of A | `035fee3cf44c` | 1 · 1/3/0 | 0 · 4/0/0 |
| +A instead of -A | `9d2a2027af7b` | 1 · 2/2/0 | 0 · 4/0/0 |
| P1 record for both passes | `4d6c2d590599` | 1 · 3/1/0 | 0 · 4/0/0 |
| Omit +0x58 Tx shift | `6bbca36329c3` | 1 · 3/1/0 | 0 · 4/0/0 |
| Restore draft +0x64 yaw kick | `b6b9abf22b41` | 1 · 3/1/0 | 0 · 4/0/0 |
| Use +0x58 for viewer elevation | `94a80d3a8afa` | 1 · 3/1/0 | 0 · 4/0/0 |
| Ignore missing record | `8391fd26bbfc` | 1 · 3/1/0 | 0 · 4/0/0 |

Candidate: six groups 0 · 147/0/0; including shake, focus and hit feedback
0 · 156/0/0. Full Assets 0 · 4972/0/0; Gpu 0 · 144/0/0; FcMainMenu
build 0. The first redirected Assets run (1 · 4941/31/0) lacked the expected
relative build/tools/tests paths. Re-ran with the actual worktree fixtures at the
expected output depth, without changing tests or candidate code.

At PS1 reference `76bbd148`, sandbox SIGSYS blocked GCC. The existing QEMU binaries
(not freshly rebuilt) passed leaf_math, leaf_scene, leaf_hud_r4 and env (58 reference
vectors; 59 using the port file). EnvironmentVectorTests ran 50/0/0; the
TRANSPOSE, MULMV, VIEW and XF1D4 rows are not in that .NET class. No hardware claim.

## Open

- **Delivery at this base (re-pinned at `cd239d6`, 2026-12-21; the Problem/Evidence line
  numbers are historical pre-change quotes).** `src/FutureCop.View/LevelScene.cs` (SHA-256
  `5eaf0fa0cf49bea18dbc26952652cff120fca22e2e38aa77a2c12033f01359c1`): public listener
  overrides `SoundListener` `:245`, `SecondSoundListener` `:252`; focus helper doc `:255-264`
  (the "other retail consumers are not wired" sentence `:260-263`; `D_8009F9A0` also cited at
  `:2223-2224`), `CameraOverrideFocus` property `:265`, `SetCameraOverrideFocus` `:281-304`
  (message-2 `0x40` guard `:288`, message-6 take/release `:290-299`, message-5 clear
  `:300-302`); listener resolution `DefaultSoundListener` `:312`,
  `DefaultSecondSoundListener` `:318`, `FocusOrPlayerPosition` `:326-329`,
  `ActiveSoundListener` `:335`, `ActiveSecondSoundListener` `:343`. Drawn-view path:
  `UseOrbitYawForTests` `:4723`, `DrawnViewYawDegrees` `:4761-4762`,
  `DrawnViewElevationDegrees` `:4776`, `DrawnViewBoomDistance` `:4793`, `DrawnView`
  `:4812-4854` (record branch `:4814-4836`, orbit `Turn` `:4838-4839`, shake axis pair
  `:4841-4842`, `Project` `:4846-4847`, Tx/Ty/Tz `:4850-4852`); `Render` `:4863-4867` (solo
  `RenderPass` call `:4866`); `RenderSplit` `:4938-4954` (pass calls `:4950`,`:4952`,
  view-state capture/restore `:4951`,`:4953`); `RenderPass` `:5041` (body call `:5052`),
  `RenderPassBody` `:5070` (per-pass listener yaw `:5087-5089`, record-eye focus branch
  `:5095-5099`, orbit eye base `:5115-5117`); `frameDelta` shake-decay forwards `:4038`,`:4050`.
  `src/FutureCop.Game/ChaseCameraState.cs` (SHA-256
  `5baa478e514d7a3f1f9fd9ff8b85fc81c8ef73fb91f6841b413b66a91086abba`): `CameraYaw` `:121`,
  `Shake` `:230`, `ShakeOffsets` `:246`, `ShakeAxis64Displacement` `:253`,
  `ShakeAxis58Displacement` `:262`, update/ease `:458-524`, `SetCameraRotation` `:594-601`
  with the yaw assignment `CameraYaw = yaw` at `:600`, `DecayShake` `:809-812`.
  `src/FutureCop.Game/MapObjectRegistry.cs` (SHA-256
  `488a4d9bcd9af2ab28133ba7b9abb237bc869ed7c8d685b8ae7c0eb7604a7bd6`, unchanged):
  `ResolveHandler` `:197-226` dispatches type 80 (`80 => EntityHandlerKind.CameraOverride` at
  `:224`).
- **Tests and limits.** `tests/FutureCop.Assets.Tests/SplitScreenViewTests.cs:42-50` checks the
  pre-record fallback and `:52-86` the per-record solo/split yaw; the orbit control is set at
  `:515` (arm comment `:445-454`) inside `SoloFrameIsByteIdenticalToTheRecordedBase`
  `:464-523`. `CameraOverrideFocusTests.cs:41-57,66-130,137-163,171-202` uses a real spawned
  unit but calls `SetCameraOverrideFocus` directly, then checks both listeners, eye, mixer,
  override and transitions; it is not a production type-80 take/drop test.
  `ChaseCameraShakeRoutingTests.cs:195-204` checks irregular frame decay; routing and stream
  tests check drawn displacement. The census (`CameraOverrideRetailCensusTests.cs:14-31,33-97,
  99-118`) asserts 15 archives, 6,016 Cact, 1,043 Csac, 10,977 aligned tACT chunks and no
  type 80, and checks 14 scenes at initial load; it was re-measured green at this base (see
  Status). `PositionalWorldSoundTests.cs:355` still sets its own `SoundListener` override.
  Every citation in this bullet was re-read at `cd239d6`. `UseOrbitYawForTests` is a property,
  not a class. The older multi-group, Assets and Gpu counts in Implementation are historical
  runs, not re-measurements at this base.
- **Witness W1 (run at `cd239d6`, see Status).** This pass temporarily mutated
  `DrawnViewYawDegrees` (`LevelScene.cs:4761-4762`) to `resolved.Yaw` (the drawn view reads
  the orbit yaw again instead of `ChaseCamera.CameraYaw`). After the forced `--no-incremental`
  build (exit 0) the `SplitScreenViewTests` filter exited 1, Failed/Passed/Skipped **1/19/0**
  (`SoloFrameIsByteIdenticalToTheRecordedBase` red). After
  `git checkout -- src/FutureCop.View/LevelScene.cs` and the same forced build (exit 0) all
  four filtered classes were green (0/3/0, 0/2/0, 0/20/0, 0/4/0, each exit 0) with a clean
  `git status`. `LevelScene.cs` SHA-256 before mutation and after restore, respectively:
  `5eaf0fa0cf49bea18dbc26952652cff120fca22e2e38aa77a2c12033f01359c1` /
  `5eaf0fa0cf49bea18dbc26952652cff120fca22e2e38aa77a2c12033f01359c1` (mutant:
  `ecb0a58248b861e71b2473baeb3bee86a36dcffc10de66420fc162fc7cea97eb`). The earlier pairs -
  `ea008e5c...`/`c2ba71ba...` at the `4a190bb1` pass, `77d4e4dc...`/`698d5c79...` at
  `7bcba6b1`, and the Implementation hashes `180f0852...`/`7a54d4c8...` - are for earlier file
  versions, not this base; those historical hashes are not restore evidence here.
  `MapObjectRegistry.cs` still hashes
  `488a4d9bcd9af2ab28133ba7b9abb237bc869ed7c8d685b8ae7c0eb7604a7bd6`.
- **Retail reachability evidence and caveat.** At PS1 source
  `76bbd148d7ffcbe195079bd9cd1d5aed738f094f` (re-spot-checked read-only at this pass; the
  reference worktree HEAD is that commit), `gRunGameFrameLoop.c:151-164` selects the
  focus/player position and per-view yaw, `gHandleCameraOverrideMsg.c:33,104,126,130` retains
  the take/drop branches, and `gComputeCameraEye.c:120` (`src/game/gpu-2d-hud/`) reads
  `gFocusPositions`. The assembly-level claims of the earlier Open (`asm/us/main.s:49252`
  etc.) and the further readers it listed (`gPrepareAndSubmitFrame.c:161-162`) were not
  re-verified this pass. The filtered census above re-measures the shipped data negative; it
  checks initial scene loads, not all gameplay frames. The port has no type-80 message
  producer and other focus readers remain unwired (`LevelScene.cs:260-263`); custom type-80
  data is outside the shipped-retail scope. Do not infer full production-path coverage from
  the direct-helper test or a visual result from the port-only digests.
- **Still open:** Kai's interactive window playtest (drawn view yaw and focus positions) and a
  retail shaken-view screen comparison were not performed. Full Retail Assets and Gpu
  verification on the delivery SHA, plus asset-free CI, remain lead-owned; the assignment
  prohibited the full asset suite here. Other historical mutation arms were not re-run. The
  type-80 focus path is constrained by the settled census negative (no shipped type-80
  record); the unverified claims are exactly the items listed in the two bullets above. No
  claim of an observed visual result is made.
