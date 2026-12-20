## Problem

When the window is enlarged while the boot movie is playing, the video stays small in the top-left
corner. Reported by Kai, 2026-12-16: "when i enlarge the window on my computer the video stays
small".

## Evidence

- Port: the boot movie runs as a blocking call before the menu event loop
  (`tools/FcMainMenu/Program.cs:37` runs `BootMovieSequence.Run`, the interactive loop starts at `:96`).
  At the original report (`113f956`), nothing pumped X events while it played. `MenuWindow.Present`
  (now `Program.cs:627-660`) read the window geometry when `_sizeDirty` was set, and `Pump`'s
  `ConfigureNotify` case (now `:580`) set it only after playback. `DrawMovieFrame` (now `:737-767`)
  called `Present` with stale `outWidth`/`outHeight`, so `XRenderComposite` (now `:657-658`) kept
  writing the 640x480-scaled result of the size measured at the first frame. `PollResize` (now
  `:663-670`) existed but was not called from the movie path. The current event pump is described
  under Implementation.
- At the original report, after the movie ended the menu loop called `Pump`, the queued
  `ConfigureNotify` set `_sizeDirty` and the menu filled the enlarged window; only the movie frames
  were affected.
- Retail: the PS1 output is a fixed framebuffer and the movie playback configures a 320x240 draw and
  display environment (`0x140 x 0xF0`, `gMovieInitContext.c:129-132`; `s0 = 0x140` before the logo draw,
  `gGameMain.c:232,237`); the frames themselves are 320x224 (`EA_LOGO.FSV`) and 320x192
  (`MOVIES/INTRO.WVE`) drawn at mode 4, y 0 / y 0x18 (`gGameMain.c:237-240`,
  `gDrawImageResource.c:51-59`). The 640x480 pixmap is the launcher's own 2x target
  (`Program.cs:7`, `SetupScaledTarget` `:591-618`). There is no window to resize, so this is a
  host launcher presentation defect, not a parity gap; the expected behaviour is the same scaling
  the menu already gets from `MenuWindow.Present`.
- Disc: not applicable (host-only presentation path).

## Task

Make the boot movie follow window resizes while it plays: refresh the composite size on resize during
`BootMovieSequence.Run` playback (same `XRender` scale path the menu uses), without changing the
decoded frames or the retail timing, and keep the existing post-movie redraw working. Boot movie
audio (todo 286) and skipping (todo 288) are separate entries.

## Acceptance

- Enlarging or shrinking the window during the boot movie keeps the frame filling the whole window
  (scaled, no stale strip left where the window grew); the menu is correct at the same size
  afterwards.
- A test on the production scale calculation (target size -> source transform / filter choice) with a
  mutation proof (size refresh disabled -> RED, restored byte-identically, rebuilt green); the X11
  event wiring is checked by Kai's visual check.
- Kai's check: resize during the EA logo and during the intro, window still filled.

## Status

Re-verified at base `4a190bb1b1a9cc3c43110d746c24c04f0d130178` (initially implemented on
`task/1221-287`, previously verified at `74b83c2` and `57aec567`). The tree moved between
`57aec567` and `4a190bb1` (the boot-movie block of `tools/FcMainMenu/Program.cs` around `:24-47`
gained lines), so every `Program.cs` citation in this file is re-pinned at this base;
`src/FutureCop.Assets/FrameScale.cs` and `tests/FutureCop.Assets.Tests/BootMovieRescaleTests.cs`
are byte-identical to `57aec567` and keep their pins:
- `src/FutureCop.Assets/FrameScale.cs` (SHA-256
  `53cf656758e204aff0b677e9fbff6af6b1bf770c96eed92a9ba1232eaa7ad847`): `FrameScale.Compute`
  (`:21-26`) and `FrameScale.NeedsRefresh` (`:45-46`).
- `tools/FcMainMenu/Program.cs` (SHA-256
  `65f508a14066fb2f32f41274482ad4a1c866354e7e7a216cc5e839272e11f1a5`): 640x480 frame size (`:7`),
  `BootMovieSequence.Run` call (`:37-38`), interactive loop (`:96`), `PumpResize` (`:484-497`),
  `Pump` `ConfigureNotify` case (`:580`), 640x480 target pixmap (`SetupScaledTarget` `:591-618`,
  `XCreatePixmap` at `:595`), `MenuWindow.Present` (`:627-660`, calling `FrameScale.NeedsRefresh`
  at `:634`, `FrameScale.Compute` at `:651`, `XRenderSetPictureTransform`/`XRenderSetPictureFilter`
  at `:652-653`, and `XRenderComposite` at `:657-658`), `PollResize` (`:663-670`), and
  `DrawMovieFrame` (`:737-767`, calling `PumpResize(); Present();` at `:765-766`).
- `tests/FutureCop.Assets.Tests/BootMovieRescaleTests.cs` (`:11-95`, 5 `[Fact]` tests at
  `:16,29,49,67,83`; the resize-signal refresh assertion at `:78`).

Measured builds and filtered tests at `4a190bb1` (clean worktree):
- `dotnet build tools/FcMainMenu/FcMainMenu.csproj -m:1`: exit 0 (**3 warnings / 0 errors** on the
  clean build — `src/FutureCop.View/WireframeScene.cs` CS8618 at `:113`, CS8602 at `:329`, CS0649
  at `:96`, all still at those lines).
- `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`: exit 0 (24
  warnings / 0 errors incrementally after `FcMainMenu` built `FutureCop.View`; `--no-incremental`
  rebuilds emit **27 warnings / 0 errors**).
- `dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~BootMovieRescaleTests"`
  (with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC="$PWD/build/disc/files"`,
  `FUTURECOP_SLUS="$PWD/build/disc/files/SLUS_007.39"`): exit 0 (**0 failed / 5 passed / 0 skipped**).

Witness mutation at `4a190bb1`:
- Dropped `sizeDirty ||` from `FrameScale.NeedsRefresh` (`src/FutureCop.Assets/FrameScale.cs:45-46`),
  forced `--no-incremental` rebuild of `FutureCop.Assets.Tests.csproj` (exit 0, 27 warnings / 0
  errors), and ran `--filter "FullyQualifiedName~BootMovieRescaleTests"`: **exit 1 (1 failed / 4
  passed / 0 skipped)**; `SizeRefreshFollowsTheResizeSignalNotTheFirstFrame` failed at
  `BootMovieRescaleTests.cs:78` (`Assert.True() Failure`, `Expected: True`, `Actual: False`).
- Restored `src/FutureCop.Assets/FrameScale.cs` byte-identically with `git checkout --` (SHA-256
  `53cf656758e204aff0b677e9fbff6af6b1bf770c96eed92a9ba1232eaa7ad847` before and after; the mutated
  file hashed `c4fd36144cafb64e337a418bd8cb45a5b6a533f86bfccfec7c7fcd5a458d151d`), forced
  `--no-incremental` rebuild (exit 0, 27 warnings / 0 errors), and re-ran
  `--filter "FullyQualifiedName~BootMovieRescaleTests"`: **exit 0 (0 failed / 5 passed / 0 skipped)**.

## Open

- Kai's visual / interactive X11 check has **not** been performed: launch `FcMainMenu` on a live
  display, enlarge and shrink the window during both the EA logo and `MOVIES/INTRO.WVE`, and
  confirm the frame stays scaled to fill the window with no stale strip and the main menu
  afterwards stays at that size.
- Automated coverage (`BootMovieRescaleTests`) exercises only `FrameScale.Compute` and
  `FrameScale.NeedsRefresh`; the X11 event pumping (`PumpResize` at `tools/FcMainMenu/Program.cs:484-497`),
  window geometry query, and `XRender` composite path in `MenuWindow.Present` (`:627-660`) and
  `DrawMovieFrame` (`:737-767`) remain unverified by automated tests.

## Implementation

- `src/FutureCop.Assets/FrameScale.cs` (new, pure): `FrameScale.Compute(sourceWidth, sourceHeight,
  targetWidth, targetHeight)` returns the 16.16 fixed point source/target matrix
  (`XRenderSetPictureTransform`) plus the filter choice (`nearest` only for a 1:1 window, `bilinear`
  otherwise), and `FrameScale.NeedsRefresh(sizeDirty, targetWidth, targetHeight)` is the re-read
  decision: dirty resize signal or no measured size yet.
- `tools/FcMainMenu/Program.cs:627-660` `MenuWindow.Present` now asks `FrameScale` for both instead of
  carrying the matrix and filter inline, so the menu and the movie composite through one calculation.
  The stale `outWidth`/`outHeight` strip of the report came from the missing event pump, not from the
  transform: `Present` already re-reads the geometry when `_sizeDirty` is set, but nothing set it
  during playback.
- `tools/FcMainMenu/Program.cs:484-497` `PumpResize` drains only `ConfigureNotify` (22) and
  `Expose` (12) with `XPeekEvent`/`XNextEvent` and stops at any other event, so keys stay queued for
  `TakeSkipKeyPress` (todo 288's skip path, unchanged) and for `Pump`. `DrawMovieFrame` calls it
  right before `Present` (`:765`), which makes the frame being presented the first one at the new
  size instead of waiting for the first menu frame.
- No change to the decoded frames, the frame deadlines, `WveMoviePlayer`/`WveDemux` (todo 286) or the
  skip-key handling.
- `tests/FutureCop.Assets.Tests/BootMovieRescaleTests.cs` (new, 5 tests): 640x480 1:1 -> `nearest`
  with the identity matrix; 1280-wide-and-960-high window -> `bilinear` with `0x8000` on both axes
  and one axis independent on a 1280x480 window; 320x240 shrink -> `bilinear` with `0x20000`, plus
  the truncating 641x481 ratio; the refresh driven by the resize signal rather than the first frame;
  and the movie-time scale equalling the menu scale for the same window size.
