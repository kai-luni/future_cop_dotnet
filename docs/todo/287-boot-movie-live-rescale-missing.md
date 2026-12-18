## Problem

When the window is enlarged while the boot movie is playing, the video stays small in the top-left
corner. Reported by Kai, 2026-12-16: "when i enlarge the window on my computer the video stays
small".

## Evidence

- Port: the boot movie runs as a blocking call before the menu event loop
  (`tools/FcMainMenu/Program.cs:34` runs `BootMovieSequence.Run`, the interactive loop starts at `:92`).
  At the original report (`113f956`), nothing pumped X events while it played. `MenuWindow.Present`
  (now `Program.cs:623-656`) read the window geometry when `_sizeDirty` was set, and `Pump`'s
  `ConfigureNotify` case (now `:576`) set it only after playback. `DrawMovieFrame` (now `:733-763`)
  called `Present` with stale `outWidth`/`outHeight`, so `XRenderComposite` (now `:653-654`) kept
  writing the 640x480-scaled result of the size measured at the first frame. `PollResize` (now
  `:659-666`) existed but was not called from the movie path. The current event pump is described
  under Implementation.
- At the original report, after the movie ended the menu loop called `Pump`, the queued
  `ConfigureNotify` set `_sizeDirty` and the menu filled the enlarged window; only the movie frames
  were affected.
- Retail: the PS1 output is a fixed framebuffer and the movie playback configures a 320x240 draw and
  display environment (`0x140 x 0xF0`, `gMovieInitContext.c:129-132`; `s0 = 0x140` before the logo draw,
  `gGameMain.c:232,237`); the frames themselves are 320x224 (`EA_LOGO.FSV`) and 320x192
  (`MOVIES/INTRO.WVE`) drawn at mode 4, y 0 / y 0x18 (`gGameMain.c:237-240`,
  `gDrawImageResource.c:51-59`). The 640x480 pixmap is the launcher's own 2x target
  (`Program.cs:7,583-591`). There is no window to resize, so this is a host launcher presentation defect,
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

Code acceptance was implemented on `task/1221-287` and re-verified at package head `74b83c2`.
`DrawMovieFrame` calls `PumpResize` before `Present` (`tools/FcMainMenu/Program.cs:761-762`);
`Present` uses the production `FrameScale` refresh decision and scale (`:630,647-654`). The tests
exercise that calculation directly, not the X11 event wiring.

At `74b83c2`, `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`
exited 0 (27 warnings / 0 errors). The filtered run
`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter "FullyQualifiedName~BootMovieRescaleTests"`
exited 0 (0 failed / 5 passed / 0 skipped). `dotnet build tools/FcMainMenu/FcMainMenu.csproj -m:1`
exited 0 (0 warnings / 0 errors; incremental build).

Mutation: dropping `sizeDirty` from `FrameScale.NeedsRefresh` and rebuilding made
`SizeRefreshFollowsTheResizeSignalNotTheFirstFrame` fail (exit 1; 1 failed / 4 passed / 0 skipped).
The source was restored byte-identically (SHA-256
`53cf656758e204aff0b677e9fbff6af6b1bf770c96eed92a9ba1232eaa7ad847` before and after), rebuilt,
and the same filter returned green (exit 0; 0 failed / 5 passed / 0 skipped).

Only Kai's visual check remains: resize during the EA logo and during the intro, confirm the window
stays filled and the menu is correct afterward. It has not been performed; the X11 event wiring is
not covered by the automated tests.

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
- `tools/FcMainMenu/Program.cs:480-493` `PumpResize` drains only `ConfigureNotify` (22) and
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
