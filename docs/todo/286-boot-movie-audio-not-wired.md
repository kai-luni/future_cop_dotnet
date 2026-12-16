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

## Status

Open. A partial transport and chunk unpacker are implemented, but the boot launcher still supplies
`StopwatchMovieClock` and remains silent. No mixer or audio device consumes the chunks yet; the
production mixer-delivery count is therefore not established. Kai's listening check remains open.

## Implementation

- `WveMoviePlayer` now forwards both chunk families plus audio-start and clock-enable events to an
  optional `IMovieAudioClock`; existing clock-only callers retain their previous behaviour. A boot
  sequence test uses a **test transport**, not the production mixer, to unpack and decode all chunks:
  19 (18 au00, 1 au01) for EA_LOGO.FSV and 210 (209 au00, 1 au01) for INTRO.WVE, with nonzero PCM
  in both; the mixer receives none on the current launcher path.
- `MovieAudioChunk` ports the contiguous chunk input transformations of `gMovieAudioChunkPush.c:51-68`
  and `gMovieAudioChunkPushSplit.c:45-51,59-61`: uppercase Ad chunks have a 12-byte header, lowercase
  ad chunks have a 16-byte header, ad2 splits left/right and other ad tags duplicate mono; au chunks
  round each half down to 15-byte groups before locating the second channel. `gExpand15To16Padded.c:29-45`
  inserts the SPU flags byte. This does **not** implement ring capacity, wrapped writes or DMA.
  `PsAdpcmState` retains predictor history across the resulting chunk boundaries.
- `gMovieAudioSetVoiceAttrs.c:80-98`, checked against `tests/host/leaf_render_harness.c:1529-1604`,
  selects the left and right voices separately, sets common volume 0x3fff, each selected channel's
  volume to `gGetVoiceVolume() * 127`, and forwards pitch and SPU address. `gPlayVideoFile.c:231`
  supplies voice masks 0x400000 and 0x800000 and mode-4 pitch 0x800; these are separate SPU voices
  22 and 23, not currently assigned to streaming voices in `SoundMixer`.
- `gMovieAudioStart.c:57-83` primes three 0x300-byte transfers and keys the two voices;
  `gServiceMovieAudioIrq.c:79-110` services transfers and updates the clock. Ring consumer advancement
  is at `gStepMovieAudioSecondChannelTransfer.c:37-44`; the VSync clock also depends on
  `gMovieAudioClockEnable.c:35-37` and `gAdvanceMovieAudioCounters.c:32-34`. Unpacking alone is not
  sufficient to reproduce clock/IRQ underrun, start, shutdown or voice behaviour.
- The boot transport regression observes a test consumer and is sensitive to disabling split delivery;
  this is **not** the required mixer delivery regression. A real bounded streaming mixer implementation,
  predictor-continuous PCM output and audio-clock/device pacing, launcher wiring, regression proof
  against that mixer, and Kai's listening check remain to be done. The ordinary `Ad*` delivery arm is
  exercised with an audio-only synthetic movie, not a retail production boot path.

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
