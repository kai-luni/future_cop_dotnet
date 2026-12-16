## Problem

When the window is enlarged while the boot movie is playing, the video stays small in the top-left
corner. Reported by Kai, 2026-12-16: "when i enlarge the window on my computer the video stays
small".

## Evidence

- Port: the boot movie runs as a blocking call before the menu event loop
  (`tools/FcMainMenu/Program.cs:26` runs `BootMovieSequence.Run`, the interactive loop starts at `:73`),
  and nothing pumps X events while it plays. `MenuWindow.Present` (`Program.cs:475-511`) only reads
  the window geometry when `_sizeDirty` is set (`:482`), and `_sizeDirty` is set only by the
  `ConfigureNotify` case in `Pump` (`:428`). `DrawMovieFrame` (`:588-615`) calls `Present()` (`:614`)
  with the stale `outWidth`/`outHeight`, so `XRenderComposite` (`:508-509`) keeps writing the
  640x480-scaled result of the size measured at the first frame. `PollResize` (`:514-521`) exists but
  is not called from the movie path.
- After the movie ends the menu loop calls `Pump`, the queued `ConfigureNotify` sets `_sizeDirty`
  and the menu fills the enlarged window; only the movie frames are affected.
- Retail: the PS1 output is a fixed framebuffer and the movie playback configures a 320x240 draw and
  display environment (`0x140 x 0xF0`, `gMovieInitContext.c:129-132`; `s0 = 0x140` before the logo draw,
  `gGameMain.c:232,237`); the frames themselves are 320x224 (`EA_LOGO.FSV`) and 320x192
  (`MOVIES/INTRO.WVE`) drawn at mode 4, y 0 / y 0x18 (`gGameMain.c:237-240`,
  `gDrawImageResource.c:51-59`). The 640x480 pixmap is the launcher's own 2x target
  (`Program.cs:7,585`). There is no window to resize, so this is a host launcher presentation defect,
  not a parity gap; the expected behaviour is the same scaling the menu already gets from
  `MenuWindow.Present`.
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

Code acceptance implemented on `task/1221-287` (base `4fd6bf6`); the entry stays open for Kai's visual
check, which is the only part a headless run cannot cover. (Line numbers below are at package head `0dabd3d0`.) The launcher now drains the resize and
expose events of the blocking boot playback before every presented movie frame
(`tools/FcMainMenu/Program.cs:480` `PumpResize`, called at `:761` in `DrawMovieFrame`), so
`MenuWindow.Present` (`:623`) recomposites at the window's current size with the same XRender scale the
menu uses; the menu keeps that size afterwards because it presents through the same state.

Verified: `dotnet build tools/FcMainMenu/FcMainMenu.csproj -m:1` 0 warnings / 0 errors;
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` 0 errors;
`dotnet test --no-build --filter FullyQualifiedName~BootMovieRescaleTests` passed 5 / failed 0 /
skipped 0; `--filter FullyQualifiedName~BootIntroMovieTests` passed 5 / failed 0 / skipped 0
(retail fixture via `FC_REQUIRE_RETAIL=1`). Mutation: `FrameScale.NeedsRefresh` with the `sizeDirty`
term dropped (the resize signal no longer drives the refresh) turned
`SizeRefreshFollowsTheResizeSignalNotTheFirstFrame` RED (1 failed / 4 passed); restoring the file
byte-identically (`sha256 53cf6567…7ad847` before and after) and rebuilding is green again.

Open: Kai's visual check ("resize during the EA logo and during the intro, window still filled"). The
X11 event wiring itself is not covered by an automated test; only the scale calculation and the
refresh decision are.

## Implementation

- `src/FutureCop.Assets/FrameScale.cs` (new, pure): `FrameScale.Compute(sourceWidth, sourceHeight,
  targetWidth, targetHeight)` returns the 16.16 fixed point source/target matrix
  (`XRenderSetPictureTransform`) plus the filter choice (`nearest` only for a 1:1 window, `bilinear`
  otherwise), and `FrameScale.NeedsRefresh(sizeDirty, targetWidth, targetHeight)` is the re-read
  decision: dirty resize signal or no measured size yet.
- `tools/FcMainMenu/Program.cs:623-656` `MenuWindow.Present` now asks `FrameScale` for both instead of
  carrying the matrix and filter inline, so the menu and the movie composite through one calculation.
  The stale `outWidth`/`outHeight` strip of the report came from the missing event pump, not from the
  transform: `Present` already re-reads the geometry when `_sizeDirty` is set, but nothing set it
  during playback.
- `tools/FcMainMenu/Program.cs:480-497` `PumpResize` drains only `ConfigureNotify` (22) and
  `Expose` (12) with `XPeekEvent`/`XNextEvent` and stops at any other event, so keys stay queued for
  `TakeSkipKeyPress` (todo 288's skip path, unchanged) and for `Pump`. `DrawMovieFrame` calls it
  right before `Present` (`:761`), which makes the frame being presented the first one at the new
  size instead of waiting for the first menu frame.
- No change to the decoded frames, the frame deadlines, `WveMoviePlayer`/`WveDemux` (todo 286) or the
  skip-key handling.
- `tests/FutureCop.Assets.Tests/BootMovieRescaleTests.cs` (new, 5 tests): 640x480 1:1 -> `nearest`
  with the identity matrix; 1280-wide-and-960-high window -> `bilinear` with `0x8000` on both axes
  and one axis independent on a 1280x480 window; 320x240 shrink -> `bilinear` with `0x20000`, plus
  the truncating 641x481 ratio; the refresh driven by the resize signal rather than the first frame;
  and the movie-time scale equalling the menu scale for the same window size.
