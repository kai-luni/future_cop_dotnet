## Problem

The boot intro movie plays silently. Reported by Kai, 2026-12-16, after the boot movie was delivered
in PR #76: "video has no sound".

## Evidence

- Port: the demux routes the movie audio chunks (`Ad10`/`Ad11`/`ad10`/`ad11`/`ad20`/`ad21` ->
  `Audio`, `au00`/`au01` -> `SplitAudio`, `src/FutureCop.Assets/WveDemux.cs:86-87`) into
  `PlaybackSink.Audio` / `SplitAudio`, which only count them
  (`src/FutureCop.Assets/WveMoviePlayer.cs:179,181`; comment at `:176-178`), and
  `AudioStart` / `ClockEnable` are no-ops (`:183,185`). `git grep -n "Wve\|MovieAudioChunk"`
  in `src/FutureCop.Audio` returns nothing: no mixer path takes a movie stream.
- Port count already pinned: `tests/FutureCop.Assets.Tests/BootIntroMovieTests.cs:104-105` asserts
  19 audio chunks for `EA_LOGO.FSV` and 210 for `MOVIES/INTRO.WVE`.
- Retail: `gMovieStreamDemux.c:164` `gMovieAudioChunkPush(data)` (`func_80086FE4`,
  `src/game/video-mdec-movies/gMovieAudioChunkPush.c:37`), `:169` `gMovieAudioChunkPushSplit(data)`
  (`func_80087430`, `src/game/platform/gMovieAudioChunkPushSplit.c:33`), `:179` `gMovieAudioStart()`
  (`func_80086DB4`, `src/game/platform/gMovieAudioStart.c:49`) at frame chunk index 1, and the frame
  pacing `:185-187` spins on `gMovieAudioClockRead()` (`func_80086F44`,
  `src/game/video-mdec-movies/gMovieAudioClockRead.c:34`).
- Retail clock sources: `func_80086D74` (`gAdvanceMovieAudioCounters`,
  `src/game/boot-frontend/gAdvanceMovieAudioCounters.c:10,32-34`) is the VSync callback installed
  with `gSetVSyncCallback(gMovieAudioVSyncCallback)` (`gInitMovieAudio.c:28,91`); it adds `0x100` to
  `state->value` (`+0x7B24`) and increments `state->count` (`+0x7B28`) while `state->active`
  (`+0x7B20`) is set. The SPU IRQ callback is `gServiceMovieAudioIrq` (`func_80086AC0`,
  `src/game/boot-frontend/gServiceMovieAudioIrq.c:31,68`), re-installed at `:111`, primed once by
  `gMovieAudioStart` (`gMovieAudioStart.c:78`) and writing `unk7B24 = gScaleMovieAudioClock(val)` at
  `gServiceMovieAudioIrq.c:105`.
- Retail setup: `gInitMovieAudio` (`func_80087824`; cited at `WveMoviePlayer.cs:19` and
  `gInitMovieAudio.c:75` at `WveMoviePlayer.cs:8-9`, and `gInitMovieAudio.c:84` at
  `WveMoviePlayer.cs:94`) is declared at `gInitMovieAudio.c:60`, zeroes the state block at `:75`,
  stores the buffer/mode arguments at `:80-84`, calls `gMovieAudioSetVoiceAttrs` twice at `:85-86`,
  removes the SPU IRQ hook with `gSpuInstallIrqCallback(0)` at `:88` (0 removes the hook,
  `gSpuInstallIrqCallback.c:14`; the call returns the previous handler, `:40-44`, kept in
  `state->irq` and restored by `gShutdownMovieAudio.c:63`) and sets the SPU DMA transfer
  callback `gMovieAudioDmaCompleteCallback` with `gSpuSetTransferCallback` at `:89`.
- Disc: `EA_LOGO.FSV` (771 144 bytes, 19 audio chunks), `MOVIES/INTRO.WVE` (11 954 388 bytes,
  210 audio chunks).
- Not yet pinned: the SPU ring-buffer layout and voice attributes the movie chunks use
  (`gMovieAudioSetVoiceAttrs`, `func_80086C74`), how the pushed chunks are unpacked into SPU
  samples inside `gMovieAudioChunkPush` / `gMovieAudioChunkPushSplit`, and which voice/channel slot
  of `src/FutureCop.Audio` a movie stream would feed.

## Task

Deliver the movie audio stream for the boot path: decode the pushed chunks and play them through the
existing SPU mixer (`src/FutureCop.Audio`), and pace the frames off that same audio clock instead of
the host `StopwatchMovieClock` (`tools/FcMainMenu/Program.cs:26`). The transport must be the one
`WveMoviePlayer` exposes so mission/attract `.wve` clips can reuse it without rework. Boot movie
skipping (todo 288) and live rescaling (todo 287) are separate entries.

## Acceptance

- The boot movie is audible with the retail chunk timing; the mixer receives the same chunk counts
  the player already reports (19 / 210) and the frame deadlines follow the audio clock.
- A regression test on the production boot path covering the audio delivery (chunk -> mixer) with a
  mutation proof (delivery arm disabled -> RED, restored byte-identically, rebuilt green).
- Kai's listening check of the boot sequence.
