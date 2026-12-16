## Problem

The boot movie cannot be skipped. Reported by Kai, 2026-12-16, after the boot movie was delivered in
PR #76: "what to press to skip the video?".

## Evidence

- Retail: the movie demux polls both pads every chunk (`gMovieStreamDemux.c:102-103`,
  `gPollPadButtons(0)/(1)` masked with `0x40080000`). Any new watched bit after four chunks ends the
  stream (`:106-113`: `ok = 0`, and when the new bit is Cross `0x80000` it also sets
  `gMovieAbortFlag = 1`), so pressing Cross skips the movie. `gMovieAbortFlag` is cleared per video
  layer open (`gOpenVideoLayer.c:100`), so the next movie in the sequence starts fresh.
- Port: `WveDemux.Run` already implements that rule (`src/FutureCop.Assets/WveDemux.cs:59-66`) and
  `WveMoviePlayer.Play` takes the `pollPad` callback (`src/FutureCop.Assets/WveMoviePlayer.cs:112-115`),
  forwarded by `BootMovieSequence.Run` (`src/FutureCop.Assets/BootMovieSequence.cs:69,83`). The
  launcher passes none (`tools/FcMainMenu/Program.cs:26`), so `PlaybackSink.PollPad` returns 0
  (`WveMoviePlayer.cs:168`) and the demux never aborts: both movies always play to the end
  (913 frames at 40 ms each, about 36 s).
- Port: nothing reads keys during the boot call — `MenuWindow.Pump` (`Program.cs:407-433`) runs only
  in the menu loop after it; the port's Cross key is `X` (`tools/FcMainMenu/MenuFlow.cs:1078`).
- Disc: `EA_LOGO.FSV` (771 144 bytes, 75 frames), `MOVIES/INTRO.WVE` (11 954 388 bytes, 838 frames).

## Task

Wire the launcher's skip key into the boot playback through the existing `pollPad` callback: a key
press reports the watched Cross bit (`0x80000`) on port 0 so the demux aborts the current movie
exactly like retail. One press skips the current movie only; the next movie starts fresh, as the
flag is cleared per layer open. Keys: Escape, Return, KpEnter, Space and `X`. Update the launcher's
key hint line. Do not change `WveDemux`'s abort rule,
the decoder or the frame timing; audio (todo 286) and rescaling (todo 287) are separate entries.

## Acceptance

- Pressing one of those keys during a boot movie ends that movie at the next chunk boundary
  (`WveDemuxResult.Aborted`, far fewer than its 75 / 838 frames) and the following movie still plays
  to the end unless the key is pressed again; without a press the boot path is unchanged.
- A regression test on the production `BootMovieSequence.Run` path with the real disc files and the
  deterministic clock: skip during the logo -> first playback `Aborted` with the measured frame
  count, second playback `Complete` with 838 frames; mutation proof (skip bit not reported ->
  RED, restored byte-identically, rebuilt green).
- Kai's check: a key press skips the running movie.
