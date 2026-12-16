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
