Status: OPEN — pkg 1227 delivered nothing new for this entry (verified nothing left to do in the pkg 1227 scope: the movie audio was already delivered at base; see the existing Status sections); the Open items below stay open.

## Status (pkg 1227)

No pkg 1227 branch or commit exists for this entry: verification found nothing left to do — the
movie audio was already delivered at base (see the existing Status sections below). Kai's listening
check and the other Open items below stay open.

## Status

Re-verified 2026-12-20 at base `4a190bb1b1a9cc3c43110d746c24c04f0d130178` (branch `task/1222-286`,
docs-only; the Status blocks below are kept unchanged as history). The delivery is present at this
base and every citation relied on here was re-pinned against the working tree:
`tools/FcMainMenu/Program.cs:24-40` (boot block: `BootMovieAudio.TryStart()` at `:31`, the skip
`if (bootAudio != null)` at `:32`, `BootMovieSequence.Run(..., bootAudio.Clock, ...)` at `:37-38`),
`:47` (`FrontEndMoviePlayer` with its own `StopwatchMovieClock`), `:153-161` (`BootMovieAudio.TryStart`,
the `pw-play` `ProcessStartInfo` at `:158`), `src/FutureCop.Assets/BootMovieSequence.cs:87-90` (`Run`
signature, `ArgumentNullException.ThrowIfNull(clock);` at `:90`), `src/FutureCop.Assets/WveMoviePlayer.cs:11-21`
(`IMovieClock.Read()`), `:214-224` (`PlaybackSink.Audio` / `SplitAudio` forwarding to `IMovieAudioClock`),
`:226` / `:228` (`AudioStart` / `ClockEnable`), `src/FutureCop.Assets/WveDemux.cs:86-87` (`sink.Audio` /
`sink.SplitAudio` routing), `src/FutureCop.Audio/SoundMixer.cs:44-52` (voice masks `0x400000` / `0x800000`,
mode-4 pitch `0x800`, `0x3C00` ring), `:1327` (`ScaleMovieAudioClock`), `:1383`
(`PushMovieSplitAudioChunk`), `:1531` (`CreateMovieAudioClock`), `src/FutureCop.Audio/MovieAudioChunk.cs:20`
(`ReadOnlySpan<byte>` unpack overload), `tests/FutureCop.Assets.Tests/MovieAudioTests.cs:58-70`
(`BootSequenceRefusesAMissingClockInsteadOfSubstitutingAHostStopwatch`), `:207`, `:268`, `:293` (the
three named regressions), and `tests/FutureCop.Assets.Tests/BootIntroMovieTests.cs:104-105` (19 / 210
chunk asserts). The retail C citations were spot-checked against the evidence repo and match
(`gMovieStreamDemux.c:164,169,179,185-187`).

Builds at this base: `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1`
exit 0 (27 warnings, 0 errors) and `dotnet build tools/FcMainMenu/FcMainMenu.csproj -m:1` exit 0
(0 warnings, 0 errors). Filtered runs with `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`
(`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter
"FullyQualifiedName~<Class>"`; counts are Failed / Passed / Skipped): `MovieAudioTests` exit 0 —
0 / 10 / 0, `BootIntroMovieTests` exit 0 — 0 / 5 / 0.

Mutation witness re-armed at this base: `src/FutureCop.Assets/BootMovieSequence.cs:90`
(`ArgumentNullException.ThrowIfNull(clock);`) replaced with `clock ??= new StopwatchMovieClock();` —
the removed fallback reintroduced inside the sequence. Forced `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental` exit 0, then
`FullyQualifiedName~MovieAudioTests` exit 1 — Failed 1 / Passed 9 / Skipped 0 — with
`BootSequenceRefusesAMissingClockInsteadOfSubstitutingAHostStopwatch` RED
("Assert.Throws() Failure: No exception was thrown", `MovieAudioTests.cs:67`). Restored via
`git checkout --`; SHA-256 before and after:
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7` /
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7` (equal; worktree clean at commit
time). Forced `--no-incremental` rebuild exit 0 and green rerun: `MovieAudioTests` exit 0 — 0 / 10 / 0,
`BootIntroMovieTests` exit 0 — 0 / 5 / 0, `FcMainMenu` build exit 0.

Not run here: the full asset suite (orchestrator's job) and any live `pw-play` output device; Kai's
listening check remains open (see `## Open`). No audible result is claimed.

## Status

Task 286 removal delivered 2026-12-20 in this commit on branch `task/1221-286` (base
`80d974194737fe251f2778e1af804f1bf99079d3`; the older Status blocks below are kept unchanged as
history). Kai decision 2026-12-20: the labelled deviation is removed — the boot movie no longer falls
back to `StopwatchMovieClock` when `pw-play` cannot start. Chosen behaviour: `BootMovieAudio.TryStart()`
already reports the error on stderr, and the launcher now skips the boot movie playback instead of pacing
frames off the host stopwatch (`tools/FcMainMenu/Program.cs:27-39`). Reason: `WveMoviePlayer` paces every
frame deadline off `IMovieClock.Read()` (`src/FutureCop.Assets/WveMoviePlayer.cs:11-21`), so without the
audio clock there is no retail pacing source; substituting a host stopwatch would reintroduce exactly the
deviation Kai removed, and no other mechanic is invented. The rest of the launcher keeps working,
including `FrontEndMoviePlayer` with its own `StopwatchMovieClock`
(`tools/FcMainMenu/Program.cs:47`) — that line is the separate front-end clip path (item 3 of the Crime War cooperative entry) and
is untouched. The skip path (todo 288) is unchanged and still green (`BootIntroMovieTests`). The
launcher-side skip decision lives in `Program.cs` top-level code, which the headless test project does
not compile, so the focused test pins the sequence-side contract it relies on: `BootMovieSequence.Run`
rejects a null clock before any resource is resolved, so no host-clock fallback can hide inside the boot
path (`tests/FutureCop.Assets.Tests/MovieAudioTests.cs:58-71`,
`BootSequenceRefusesAMissingClockInsteadOfSubstitutingAHostStopwatch`).

Verification at this base: `dotnet build tools/FcMainMenu/FcMainMenu.csproj -m:1` exit 0 (0 errors) and
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1` exit 0. Filtered runs with
`FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39` (`dotnet test
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter
"FullyQualifiedName~<Class>"`; counts are Failed / Passed / Skipped): `MovieAudioTests` exit 0 —
0 / 10 / 0 (the 9 previous tests plus the new one), `BootIntroMovieTests` exit 0 — 0 / 5 / 0.

Mutation witness: `src/FutureCop.Assets/BootMovieSequence.cs:90`
(`ArgumentNullException.ThrowIfNull(clock);`) replaced with `clock ??= new StopwatchMovieClock();` — the
removed fallback reintroduced inside the sequence. Forced `dotnet build
tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental` exit 0, then
`FullyQualifiedName~MovieAudioTests` exit 1 — Failed 1 / Passed 9 / Skipped 0 — with the new test RED
("Assert.Throws() Failure: No exception was thrown"). Restored via `git checkout --`; SHA-256 before and
after: `30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7` /
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7` (equal; worktree clean at commit
time). Forced `--no-incremental` rebuild exit 0 and green rerun: `MovieAudioTests` exit 0 — 0 / 10 / 0,
`BootIntroMovieTests` exit 0 — 0 / 5 / 0, `FcMainMenu` build exit 0.

Not run here: the full asset suite (orchestrator's job) and any live `pw-play` output device; Kai's
listening check remains open (see `## Open`). No audible result is claimed.

## Status

Re-verified 2026-12-18 at base `57aec567601781c6632155bc98def38c4e918e5c` (branch `task/1222-286v`,
docs-only; the older Status block below is kept unchanged as history). The delivery is present at
this base and every cited port symbol exists at the cited line: `WveDemux.cs:86-87` (`sink.Audio` /
`sink.SplitAudio` routing), `WveMoviePlayer.cs:214-223` (`PlaybackSink.Audio` / `SplitAudio`
forwarding to `IMovieAudioClock`), `:226-228` (`AudioStart` / `ClockEnable`), `:8-9`, `:19`, `:110`
(`gInitMovieAudio` cross-references), `SoundMixer.cs:44-52` (voice masks `0x400000` / `0x800000`,
mode-4 pitch `0x800`, `0x3C00` ring), `:1327` (`ScaleMovieAudioClock`), `:1383`
(`PushMovieSplitAudioChunk`), `:1531` (`CreateMovieAudioClock`), `MovieAudioChunk.cs:20`
(`ReadOnlySpan<byte>` unpack overload), `tools/FcMainMenu/Program.cs:30-31` (`BootMovieAudio` with
`StopwatchMovieClock` fallback), `BootIntroMovieTests.cs:104-105` (19 / 210 chunk asserts), and
`MovieAudioTests.cs:193`, `:254`, `:279` (the three named regressions). The retail C citations were
spot-checked against the evidence repo and match (`gMovieStreamDemux.c:164,169,179,185-187`;
`func_80086FE4` / `func_80087430` / `func_80086DB4` / `func_80086F44` at the cited lines;
`gAdvanceMovieAudioCounters.c:10,32-34`; `gServiceMovieAudioIrq.c:31,68,105,111`). No stale citation
found; nothing needed re-pinning.

Test-project build at this base: `dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj
-m:1` exited 0 (27 warnings, 0 errors). Filtered runs with `FC_REQUIRE_RETAIL=1`,
`FC_RETAIL_DISC=$PWD/build/disc/files`, `FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`
(`dotnet test tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj --no-build -m:1 --filter
"FullyQualifiedName~<Class>"`; counts are Failed / Passed / Skipped):

- `MovieAudioTests`: exit 0 — 0 / 9 / 0
- `BootIntroMovieTests`: exit 0 — 0 / 5 / 0
- `FrontEndMovieTests`: exit 0 — 0 / 5 / 0

Mutation witness reproduced at this base (the arm this todo quotes): `SoundMixer.PushMovieSplitAudioChunk`
(`src/FutureCop.Audio/SoundMixer.cs:1383-1387`) made a no-op, forced
`dotnet build tests/FutureCop.Assets.Tests/FutureCop.Assets.Tests.csproj -m:1 --no-incremental`
(exit 0), then `FullyQualifiedName~MovieAudioTests` exited 1 — Failed 1 / Passed 8 / Skipped 0 —
with `BootProductionPathDeliversRetailChunksToSoundMixerAndPacesDeadlinesFromAudioClock` RED:
Expected `[19, 210]`, Actual `[0, 0]` (`MovieAudioTests.cs:212`). Restored via `git checkout --`
plus `touch`; SHA-256 before and after:
`511fbe9152ee0dab550388cbd3553b118ace07f263bfe8a9dddfe2350df4ccc4` /
`511fbe9152ee0dab550388cbd3553b118ace07f263bfe8a9dddfe2350df4ccc4` (equal; worktree clean at commit
time). Forced `--no-incremental` rebuild (exit 0) and green rerun: `MovieAudioTests` exit 0 —
0 / 9 / 0, `BootIntroMovieTests` exit 0 — 0 / 5 / 0, `FrontEndMovieTests` exit 0 — 0 / 5 / 0.

Not re-measured at this base: the full asset suite (orchestrator's job), the `FcMainMenu` project
build, and any live output device; the counts in the older blocks below are historical. Delivered
code and its regression tests are confirmed present and green at `57aec567`; Kai's listening check
remains open (see `## Open`); no audible result is claimed.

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
  `LinuxAudioPipe.TryLimit`, the same output path as `MenuAudio` and `LevelAudio`) and passes
  `bootAudio.Clock` to `BootMovieSequence.Run`. Task 286 (Kai decision 2026-12-20, see the Status block
  at the top) removed the `StopwatchMovieClock` fallback: when `pw-play` cannot start, the error is
  reported on stderr and the boot movie playback is skipped.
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
relying on the host `StopwatchMovieClock` (`tools/FcMainMenu/Program.cs:27-39`; the fallback was removed
by task 286, see the Status block at the top).
The transport must be the one `WveMoviePlayer` exposes so mission/attract `.wve` clips can reuse it
without rework. Boot movie skipping (todo 288) and live rescaling (delivered and removed from the
board in pkg 1226) were separate entries.

## Acceptance

- The boot movie is audible with the retail chunk timing; the mixer receives the same chunk counts
  the player already reports (19 / 210) and the frame deadlines follow the audio clock.
- A regression test on the production boot path covering the audio delivery (chunk -> mixer) with a
  mutation proof (delivery arm disabled -> RED, restored byte-identically, rebuilt green).
- Kai's listening check of the boot sequence.

## Open

- **Kai's listening check (acceptance criterion, unverified).** Nobody has listened to the boot
  sequence (`EA_LOGO.FSV` then `MOVIES/INTRO.WVE`) in `FcMainMenu` at this base; no audible result
  is claimed. The filtered tests assert chunk delivery (19 / 210), nonzero stereo PCM and
  mixer-clock deadlines in-process; they do not exercise the live output device.
- **Device-only checks (unverified).** The `pw-play` PipeWire output path
  (`tools/FcMainMenu/Program.cs:31` call, the `pw-play` start at `:158` inside `BootMovieAudio.TryStart`,
  `:153`) was not run at this base; actual sound on hardware and output latency are unobserved.
- **Full suite (not run here).** The two named filtered classes were re-run green at this base
  `4a190bb1` (`MovieAudioTests` 0 / 10 / 0, `BootIntroMovieTests` 0 / 5 / 0) and the `FcMainMenu`
  project build exited 0 (0 warnings, 0 errors); the full `FutureCop.Assets.Tests` suite remains the
  orchestrator's job and was not executed in this re-verification, so its status at this base is
  unverified here.
- **Separate entries.** Boot movie skipping (todo 288) was delivered and its todo file deleted in
  `2fc7d41` (2026-12-16); live rescaling (todo 287) was delivered in pkg 1226 (`task/1226-287`,
  commit `1aa812f`, pump drain decision covered by `BootMovieRescaleTests`; live X11 geometry and the
  XRender composite remain a playtest item) and its todo file deleted in the same package.
