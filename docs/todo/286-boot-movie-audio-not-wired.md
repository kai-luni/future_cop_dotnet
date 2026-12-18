## Problem

The boot intro movie plays silently. Reported by Kai, 2026-12-16, after the boot movie was delivered
in PR #76: "video has no sound".

## Evidence

- Port: the demux routes the movie audio chunks (`Ad10`/`Ad11`/`ad10`/`ad11`/`ad20`/`ad21` ->
  `Audio`, `au00`/`au01` -> `SplitAudio`, `src/FutureCop.Assets/WveDemux.cs:86-87`) into
  `PlaybackSink.Audio` / `SplitAudio` (`src/FutureCop.Assets/WveMoviePlayer.cs:214-223`). These
  now forward chunks to an `IMovieAudioClock` when supplied, otherwise only count them;
  `AudioStart` / `ClockEnable` also forward to that transport (`:226-228`). Before the delivery,
  these callbacks only counted chunks or did nothing, and no mixer path took a movie stream.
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
  `WveMoviePlayer.cs:110`) is declared at `gInitMovieAudio.c:60`, zeroes the state block at `:75`,
  stores the buffer/mode arguments at `:80-84`, calls `gMovieAudioSetVoiceAttrs` twice at `:85-86`,
  removes the SPU IRQ hook with `gSpuInstallIrqCallback(0)` at `:88` (0 removes the hook,
  `gSpuInstallIrqCallback.c:14`; the call returns the previous handler, `:40-44`, kept in
  `state->irq` and restored by `gShutdownMovieAudio.c:63`) and sets the SPU DMA transfer
  callback `gMovieAudioDmaCompleteCallback` with `gSpuSetTransferCallback` at `:89`.
- Disc: `EA_LOGO.FSV` (771 144 bytes, 19 audio chunks), `MOVIES/INTRO.WVE` (11 954 388 bytes,
  210 audio chunks).
- Originally not yet pinned: the SPU ring-buffer layout and voice attributes the movie chunks use
  (`gMovieAudioSetVoiceAttrs`, `func_80086C74`), how the pushed chunks are unpacked into SPU
  samples inside `gMovieAudioChunkPush` / `gMovieAudioChunkPushSplit`, and which voice/channel slot
  of `src/FutureCop.Audio` a movie stream would feed. The implementation below records these pins.

## Status

Open — only Kai's live listening check of the boot sequence (`EA_LOGO.FSV` then
`MOVIES/INTRO.WVE`) in `FcMainMenu` remains; no listening result is claimed.

At base `4288017201550d4a61e2808069977284fcbe415a`, the test-project build exited 0 (27 warnings,
0 errors). With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`, and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, filtered runs exited 0: `MovieAudioTests`
Failed 0 / Passed 9 / Skipped 0, `BootIntroMovieTests` 0 / 5 / 0, and `FrontEndMovieTests` 0 / 5 / 0.
The production boot-path regression asserts 19 / 210 mixer chunks, nonzero stereo samples and
mixer-clock deadlines; these filtered tests do not exercise the live output device.

Mutation witness at this base: making `SoundMixer.PushMovieSplitAudioChunk` a no-op and rebuilding
made `BootProductionPathDeliversRetailChunksToSoundMixerAndPacesDeadlinesFromAudioClock` fail with
expected `[19, 210]`, actual `[0, 0]`; the `MovieAudioTests` filter exited 1 (Failed 1 / Passed 8 /
Skipped 0). Source restored byte-identically (SHA-256 before and after:
`511fbe9152ee0dab550388cbd3553b118ace07f263bfe8a9dddfe2350df4ccc4`). The initial incremental
rebuild retained the mutant binary and still failed; a non-incremental rebuild exited 0 and the
filter returned Failed 0 / Passed 9 / Skipped 0, exit 0.

## Implementation

- `SoundMixer` (`src/FutureCop.Audio/SoundMixer.cs`) now owns the dedicated movie SPU voice pair
  (voices 22 and 23, masks `0x400000` / `0x800000`, mode-4 pitch `0x800` = 22050 Hz, common volume
  `0x3FFF`, per-channel volume `VoiceVolumeBase * 127` matching `gPlayVideoFile.c:231-239`,
  `gInitMovieAudio.c:62-95`, `gMovieAudioSetVoiceAttrs.c:80-98`, `gMovieSetAudioMode.c:30-33`).
  - Dual bounded `0x3C00`-byte ADPCM ring buffers with backpressure and wraparound copy
    (`gMovieAudioChunkPush.c:39-108`, `gMovieAudioChunkPushSplit.c:35-69`) feed `0x300`-byte
    transfer blocks (`gMovieAudioStart.c:51-84`, `gUploadMovieAudioBlock.c:47-73`,
    `gStepMovieAudioSecondChannelTransfer.c:35-47`, `gServiceMovieAudioIrq.c:79-112`) into persistent
    per-channel `PsAdpcmState` predictors, mixed directly in `SoundMixer.MixAdditive` / `MixInto`
    with silent fallback on underrun and key-off teardown (`gHaltMovieAudioStream.c:38-44`,
    `gShutdownMovieAudio.c:57-78`) via `IMovieAudioClock.StopAudio()` in `WveMoviePlayer.Play`.
  - `SoundMixer.ScaleMovieAudioClock` ports `gScaleMovieAudioClock.c:47-75` (mode 0 pitch `0x800`:
    `bytes * 0x14D0 / 0x1117` = `5328 / 4375`, mode 0 other pitch `0x6D440 / 0x82BA3`, mode 1
    `0x40 / 0x3F`). `SoundMixerMovieClock` (`SoundMixer.CreateMovieAudioClock`) implements
    `IMovieAudioClock` on the reusable `WveMoviePlayer` seam so mission/attract `.wve` clips reuse
    it directly; `Read()` advances strictly from audio frames consumed by `SoundMixer.MixAdditive`
    (`gMovieAudioClockRead.c:36-39`, `gMovieAudioClockEnable.c:35-45`), never from a host timer.
- `MovieAudioChunk` (`src/FutureCop.Audio/MovieAudioChunk.cs`) adds a `ReadOnlySpan<byte>` unpack
  overload for zero-copy chunk ingestion; `WveMoviePlayer` (`src/FutureCop.Assets/WveMoviePlayer.cs`)
  calls `IMovieAudioClock.StopAudio()` in `finally` on completion or skip abort.
- `tools/FcMainMenu/Program.cs` replaces the boot `StopwatchMovieClock` with `BootMovieAudio` (using
  `SoundMixer(22050)` + `pw-play --raw --rate 22050 --channels 2 --format s16 --latency 40ms -` +
  `LinuxAudioPipe.TryLimit`, the same output path as `MenuAudio` and `LevelAudio`, with
  `StopwatchMovieClock` retained only as a fallback when `pw-play` cannot start) and passes
  `bootAudio.Clock` to `BootMovieSequence.Run`.
- Measured retail boot counts (`tests/FutureCop.Assets.Tests/MovieAudioTests.cs`,
  `BootProductionPathDeliversRetailChunksToSoundMixerAndPacesDeadlinesFromAudioClock`):
  - `EA_LOGO.FSV`: 19 chunks (18 `au00`, 1 `au01`, 63,072 ADPCM bytes/ch = 110,376 PCM samples/ch,
    5.006 s at 22050 Hz, 76,810 scaled ticks vs 75,776 last-frame deadline across 75 frames) delivered
    to `SoundMixer` with nonzero stereo PCM on both channels.
  - `MOVIES/INTRO.WVE`: 210 chunks (209 `au00`, 1 `au01`, 704,640 ADPCM bytes/ch = 1,233,120 PCM
    samples/ch, 55.924 s at 22050 Hz, 858,130 scaled ticks vs 857,088 last-frame deadline across 838
    frames) delivered to `SoundMixer` with nonzero stereo PCM on both channels (229 chunks total).
  - Additional regressions pin audio-clock independence from wall time (`SoundMixerAudioClockTracksMixedAudioFramesNotHostStopwatch`)
    and `0x3C00` ring wraparound + continuous predictor + left/right voice separation on ordinary
    `ad20` chunks (`SoundMixerWrapsBoundedRingPreservesPredictorsAndSeparatesStereoVoices`).
  - Mutation proof: disabling `SoundMixer.PushMovieSplitAudioChunk` turned
    `BootProductionPathDeliversRetailChunksToSoundMixerAndPacesDeadlinesFromAudioClock` RED
    (`Expected: [19, 210], Actual: [0, 0]`, Failed: 1 / Passed: 8 / Skipped: 0); byte-identical
    restore (`sha256` `511fbe9152ee0dab550388cbd3553b118ace07f263bfe8a9dddfe2350df4ccc4`) and rebuild
    restored GREEN (`MovieAudioTests` 9/9, `BootIntroMovieTests` 5/5, `FcMainMenu` 0 warnings / 0 errors).

## Task

Deliver the movie audio stream for the boot path: decode the pushed chunks and play them through the
existing SPU mixer (`src/FutureCop.Audio`), and pace the frames off that same audio clock instead of
relying on the host `StopwatchMovieClock` (`tools/FcMainMenu/Program.cs:30-31`, retained as fallback).
The transport must be the one `WveMoviePlayer` exposes so mission/attract `.wve` clips can reuse it
without rework. Boot movie skipping (todo 288) and live rescaling (todo 287) are separate entries.

## Acceptance

- The boot movie is audible with the retail chunk timing; the mixer receives the same chunk counts
  the player already reports (19 / 210) and the frame deadlines follow the audio clock.
- A regression test on the production boot path covering the audio delivery (chunk -> mixer) with a
  mutation proof (delivery arm disabled -> RED, restored byte-identically, rebuilt green).
- Kai's listening check of the boot sequence.
