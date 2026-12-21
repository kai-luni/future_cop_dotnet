## Problem

Starting the game shows the menu straight away; retail plays the publisher logo and the intro movie
first. Reported by Kai, 2026-12-15: "intro video on game start".

## Evidence

- Retail boot (`func_80076A2C`, `gGameMain.c`): after the profile transfer and card release it calls
  `gGameMain.c:237` `gDrawImageResource(gEaLogoName, 4, 0, 0, s0, 0xF0)` (EA logo, `D_80011E3C`, disc
  file `EA_LOGO.FSV`, 771 144 bytes), then builds `gMoviePathPrefix` + `gIntroMovieFilename` —
  `Movies\\` (`D_8009F3D0`) + `Intro.wve` (`D_80011E48`) — at `gGameMain.c:239` and draws it with
  `gGameMain.c:240` `gDrawImageResource(local, 4, 0, 0x18, s0, 0xC0)`, before the front-end module
  loop starts at `gGameMain.c:248`.
- `gDrawImageResource` (`func_80089D44`, `gDrawImageResource.c:46-61`) opens the video layer with the
  mode, calls `gPlayVideoFile` (`func_80088120`, `gPlayVideoFile.c:113` — the movie player: streaming
  reader, MDEC decode, SPU audio, present) and closes the layer again when that call opened it. Its
  callers are `func_80076A2C` (EA logo and intro during boot) and `gPlayMovieClip` (`func_80082DDC`).
- Disc: `MOVIES/INTRO.WVE`, 11 954 388 bytes.
- Port: the decoders exist and are tested — `src/FutureCop.Assets/WveMovieReader.cs:133-160`,
  `src/FutureCop.Assets/MdecFrameDecoder.cs:174-182,190-224`;
  `tests/FutureCop.Assets.Tests/MdecFrameTests.cs:338-363` asserts `INTRO.WVE` has 838 frames and
  compares stored hashes for the fixture frames. The optional jpsxdec reference PNG comparison for
  chunks 0 / 100 / 400 is at `MdecFrameTests.cs:373-401`.
  Before this delivery there was no timed player, movie audio stream or boot screen; this is historical
  problem evidence, not a description of the current port.

## Task

Port the boot image/movie path: `gDrawImageResource` for the EA logo then `Movies\\Intro.wve`, with
the timed WVE/MDEC player behind it. Reuse `WveMovieReader` / `MdecFrameDecoder`; do not add a
second decoder. Movie audio delivery is tracked separately in
`docs/todo/286-boot-movie-audio-not-wired.md`. Attract movies and the mission-briefing movies that
`gPlayMovieClip` reaches are not part of this entry, so the transport the boot path needs must be one
`gPlayMovieClip` can call later without rework.

## Acceptance

- At game start the port shows `EA_LOGO.FSV` then plays `Movies\\Intro.wve`, with the retail framing
  (`gGameMain.c:237-240`: mode 4, logo at y 0, intro at y 0x18) and the retail frame timing;
  the menu appears after the movie ends.
- Decoder output for the played frames matches the jpsxdec reference (existing `MdecFrameTests`
  pins) and the player's timing is covered by a test on the production boot path, not a mock.
- A mutation proof for the new play path (movie call disabled) fails the test; restored
  byte-identically and rebuilt green. Kai's visual check of the boot sequence agrees with retail.

## Implementation

- `src/FutureCop.Assets/WveMoviePlayer.cs:95-99,114-118,131-162,172-178,232-252` — timed player
  over the ported demux loop (`WveDemux.cs:50-100`, func_800879DC) with a bounded reader stream
  (gMovieStreamReserve func_80089404), the existing
  `WveVlcTable` / `WveBlockDecoder` / `MdecFrameDecoder` (no second decoder), `FrameDeadline`
  matching gMovieFrameDeadline (func_80086F58): `index << 10` when the audio-state mode word
  (`gMovieDestStrideB`, 0x800 for the wide layer) is not 1, else `index * 0x271000 / 0xBB5`.
  Frames are decoded, held until `ClockRead() >= Deadline(index)` and then presented
  (gMovieStreamDemux.c:172-189). One instance plays one file, so `gPlayMovieClip` can drive it.
- `src/FutureCop.Assets/BootMovieSequence.cs:35-60,87-107,115-120,123-136` — gGameMain.c:237-240
  order: `Ea_logo.fsv` (D_80011E3C,
  mode 4, x 0, y 0, width/height args 0x140/0xF0) then `Movies\` + `Intro.wve` (D_8009F3D0 +
  D_80011E48, mode 4, x 0, y 0x18, args 0x140/0xC0), resolved case-insensitively under the extracted
  disc. Each draw is a full gDrawImageResource cycle (open layer for mode 4, play, close;
  gDrawImageResource.c:51-59). Both disc files are the same .WVE chunk container (EA_LOGO.FSV: 75
  MDEC frames 320x224, INTRO.WVE: 838 MDEC frames 320x192).
- `tools/FcMainMenu/Program.cs:20-40,733-767,784-793` — the launcher runs
  `BootMovieSequence.Run` on the disc root derived
  from the validated FE.MIS (disc/CW/FE.MIS -> disc) before the menu loop and before menu audio
  starts; `MenuWindow.DrawMovieFrame` presents each 320-wide frame at 2x in the 640x480 window at the
  retail y coordinate (0 / 0x18). The launcher paces the boot movie off the `BootMovieAudio` clock;
  when pw-play cannot start the boot movie is skipped (todo 286, Kai decision 2026-12-20,
  `Program.cs:27-40`), and only the front-end clip keeps a `StopwatchMovieClock` (`Program.cs:47`).
- `tests/FutureCop.Assets.Tests/BootIntroMovieTests.cs:45-55,58-78,81-147,167-187` — `[RetailFact]` drives the production
  `BootMovieSequence.Run` with the real disc files and a deterministic clock: asserts the two draw
  requests (order, mode 4, y 0 / 0x18, caller width/height args), 75 + 838 presented frames at
  320x224 / 320x192, presented clock == `index << 10` for every frame of both movies, and the stored
  jpsxdec pins (golden/mdec-frame.vectors REF rows) for INTRO chunks 0 / 100 / 400. A plain `[Fact]`
  checks `FrameDeadline` against func_80086F58 (both branches).
- Original delivery mutation proof: removed the intro draw from `BootMovieSequence.Requests()` ->
  `BootIntroMovieTests` 1 failed / 1 passed (2 total); restored byte-identically
  (sha256 14399ea1532aa38a21755befdf8593a53d193f1dfd413be85e396498c8ffac5d before and after),
  rebuilt, 2 passed / 0 failed / 0 skipped.

- Rework (review finding, launcher disc root): `Program.cs` derived the boot disc root by ascending
  two directories from the archive directory, which turned `<disc>/files/CW/FE.MIS` into
  `<disc>` (`build/disc`) instead of `<disc>/files`, so `BootMovieSequence.Resolve` returned
  `null` for both `EA_LOGO.FSV` and `MOVIES/INTRO.WVE` and the launcher played 0 frames on every
  start; it also ignored `labels.UnavailablePath` unlike the backdrop line above it. The rule now
  lives in `BootMovieSequence.DiscFilesDirectory` (one `..` from the archive's directory) and is
  covered by `BootIntroMovieTests.ArchiveDirectoryParentIsTheDiscRootBothBootMoviesResolveFrom`:
  `.../files/CW/FE.MIS` -> `.../files`, from where both boot resources resolve (771 144 /
  11 954 388 bytes), while the old two-level path resolves neither. Mutation: `DiscFilesDirectory`
  restored to two `..` -> 1 failed / 2 passed (3 total); byte-identical restore
  (sha256 `306720bcb5d4a793f7eb67b78acd274b93b5a85d3a53dc6e5e9cd1b1ebcabcf4` before and after) and
  rebuild -> 3 passed / 0 failed / 0 skipped.

- `src/FutureCop.Assets/MovieVideoModes.cs:26-44,47-59` and `WveMoviePlayer.cs:131-162` — the conversion branches of
  `gPlayVideoFile.c:156-227,245-309`: expand the selected 320x256 RGB555 page to RGB888, clear
  x 0x20..0x11F / y 0x31..0xC0 when bit 0x2 is set, then convert the active RGB888 page back to
  RGB555 after demux. `IMovieVideoSurface` defines the host page capture, presentation/copy and
  restore/copy bridge. Mode 4 does not touch the bridge. `gOpenVideoLayer.c:113-117` selects the
  narrow reservation for a display mode with bit 0 set; `gOpenVideoLayer(0x27)` derives 0x37.
- `tests/FutureCop.Assets.Tests/MovieVideoModeTests.cs` — asset-free conversion, channel, mask
  boundaries, complete 65536-value RGB555 sweep, and decoded-frame/demux ordering using the existing
  WVE vectors. A host C harness linked the actual `gPlayVideoFile.c` and exercised both modes and
  both selected/active page indices (8 cases, all passed); the fixture bridge substitutes the GPU
  operations in both C and port tests, so this is not a frontend rendering or device check.
- Mutations of `MovieVideoModes.cs`: disabled the clear -> 2 failed / 12 passed; swapped red and blue
  on convert-back -> 8 failed / 6 passed (14 tests each). Restored byte-identically (SHA256
  `fe25fa37e26cd78ed4dd133585f957699d017cf9e684d6cc3add2337737c5b63` before and after), rebuilt,
  14 passed / 0 failed / 0 skipped.

## Status (2026-12-21, base d9afba99, task/1224-276)

Closed the mode-`0x26` page-conversion residual on base `d9afba99bfa3ca368201d86f6b3ecd6b37fb3992`
(branch `task/1224-276`):

- `src/FutureCop.Assets/MovieVideoModes.cs:62-259` — added host framebuffer bridge
  `MovieVideoPageSurface : IMovieVideoSurface` owning the two 320x256 RGB555 display pages
  (`gGetSelectedLayer.c:25`, `gSelectFadeLayer.c:50-63`) and two 320x256 RGB888 movie pages
  (`gMovieSliceContext->unk114`, `gResetMovieFrameBuffers.c:57`, `gMovieSliceFeedRows.c:138`,
  `gMoviePresentFrame.c:45-48`). `CaptureSelectedRgb555` reads page `1 - SelectedLayer`
  (`gPlayVideoFile.c:163-171`); `PresentPreparedRgb888` loads and duplicates the prepared RGB888
  page across both movie pages (`gPlayVideoFile.c:203-226`) and resets `ActiveMoviePage = 0`
  (`gPlayVideoFile.c:229`); `PresentMovieFrame` composites each decoded MDEC frame onto
  `ActiveMoviePage` at `(x, y)` while keeping the converted menu surround intact and flips
  `ActiveMoviePage = 1 - ActiveMoviePage` (`gMoviePresentFrame.c:45-48`); `CaptureActiveRgb888`
  reads page `1 - ActiveMoviePage` (`gPlayVideoFile.c:252-259`); `RestoreRgb555` writes and
  duplicates the restored RGB555 page to both display pages and sets `SelectedLayer = 1 - mode`
  (`gPlayVideoFile.c:282-308`).
- `src/FutureCop.Assets/FrontEndMovie.cs:52-101,110-143` — `FrontEndMovie.Play` no longer clears
  `PageConversionBit` (`0x04`): it passes `draw.Mode` verbatim (`0x26` for `SmallLayout`, `4` for
  wide layouts 0/2 per `gPlayMovieClip.c:52-60` and `gOpenVideoLayer.c:126-134`), resolves a real
  `MovieVideoPageSurface` (or `sink as IMovieVideoSurface` / explicit `videoSurface`) whenever
  `(displayMode & 0x24) == 0x24`, composites each decoded frame onto the page surface before
  forwarding to `sink.Present`, and leaves wide mode-4 playback untouched. `FrontEndMoviePlayer.VideoSurface`
  defaults lazily to `Sink as IMovieVideoSurface ?? new MovieVideoPageSurface()`.
- `tools/FcMainMenu/Program.cs:61-70,578-597,791-847,864-880` — `MenuWindow` owns a
  `MovieVideoPageSurface` fed from `FrontEndBackdrop.RenderMenuFrame` in `DrawMenuBackground`
  (`CaptureFromRgb24(menuRgb, width, height, 2)`), presents prepared/composited RGB888 pages and
  restored RGB555 pages at 2x via `FrameBlit.RgbToBgrx` (`DrawMoviePageRgb888` / `DrawMoviePageRgb555`),
  and passes `VideoSurface = window.MovieSurface` into `FrontEndMoviePlayer`. `WindowMovieSink.Present`
  defers to `window.MovieSurface` while `IsMoviePageConversionActive` is true and keeps
  `window.DrawMovieFrame` verbatim for mode-4 boot and wide clips.
- `tests/FutureCop.Assets.Tests/FrontEndMovieGuardTests.cs:325-611` — added three production-path
  tests: `DefaultFrontEndMoviePlayerKeepsConversionBitAndRoundTripsNarrowClip` (asset-free default
  binding), `ShippedNarrowClipRoundTripsRetailBackdropThroughHostPageSurface` (`[RetailFact]`
  driving retail `CW/FE.MIS` main-menu backdrop -> `RenderMenuFrame` -> `MovieVideoPageSurface` ->
  `MenuFlow` -> `FrontEndMovie.Play` on shipped 256x144 `MOVIES/CWRULES.WVE` -> `FrameBlit.RgbToBgrx`
  -> duplicated RGB555 restore), and `WideLayoutLeavesPageBridgeUntouchedAndSelectedLayerOneReadsPageZero`
  (mode-4 isolation + `SelectedLayer == 1` page-0 polarity).

Verification with `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files`,
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`:
- Non-incremental builds: `FutureCop.Assets.Tests.csproj` rc 0 (28 warnings, 0 errors);
  `tools/FcMainMenu/FcMainMenu.csproj` rc 0 (3 warnings, 0 errors). No digest moved.
- Filtered classes (unpiped, `--no-build -m:1`): `BootIntroMovieTests` Failed 0 / Passed 5 / Skipped 0 (rc 0);
  `BootMovieRescaleTests` 0 / 5 / 0 (rc 0); `FrontEndMovieTests` 0 / 5 / 0 (rc 0);
  `FrontEndMovieGuardTests` 0 / 8 / 0 (rc 0); `MovieVideoModeTests` 0 / 14 / 0 (rc 0);
  `MovieAudioTests` 0 / 10 / 0 (rc 0); `FrontEndMissionMovieTests` 0 / 4 / 0 (rc 0);
  `FrontEndClockResidualTests` 0 / 4 / 0 (rc 0); `MenuFlowTests` 0 / 76 / 0 (rc 0);
  `MdecFrameTests` 0 / 10 / 0 (rc 0).
- Mutation proof: clearing `PageConversionBit` at `src/FutureCop.Assets/FrontEndMovie.cs:76`
  (`int displayMode = draw.Mode & ~PageConversionBit;`, sha256
  `3b22d3e97ce7b7054fadd2802d81f2de64306e46a6d3605cdd5e619cebe5c071`), non-incremental rebuild rc 0,
  `FrontEndMovieGuardTests` Failed 3 / Passed 5 / Skipped 0 (rc 1 — all three new conversion-bridge
  tests failed observing `(0, 0, 0, 0, 0)` / `(0, 0, 0, 0)`). Restored byte-identically
  (sha256 before == after:
  `81effd3d7762db68c89d3361e2828001735ca8c24cc9d229e873784f639ebd55` /
  `81effd3d7762db68c89d3361e2828001735ca8c24cc9d229e873784f639ebd55`), non-incremental rebuilds rc 0,
  `FrontEndMovieGuardTests` Failed 0 / Passed 8 / Skipped 0 (rc 0).

## Status (2026-12-20, re-pin at base 4a190bb1)

Docs-only re-verification at base `4a190bb1b1a9cc3c43110d746c24c04f0d130178`, branch `task/1222-276`
(package 1221, including the todo 286 launcher change, landed since the previous re-verification).
Two texts were stale at this base and are corrected in this delivery:

- The Open section still described a `StopwatchMovieClock` fallback "at `Program.cs:30-31`". Todo 286
  (commit `f9d2151`, Kai decision 2026-12-20) removed the boot-movie stopwatch fallback: when
  `BootMovieAudio.TryStart` cannot start pw-play the launcher now skips the boot movie
  (`tools/FcMainMenu/Program.cs:27-40`, the `BootMovieSequence.Run` call at :37-38). The only
  remaining `StopwatchMovieClock` is at `Program.cs:47`, pacing the front-end clip
  (`FrontEndMoviePlayer`).
- The Implementation bullet's launcher citation `Program.cs:24-36,733-763,781-789` (exact at the
  previous base `87727b4`) moved with the 286 edit; re-pinned to `Program.cs:20-40` (boot block:
  disc root :24, audio start :31, run :37-38), `733-767` (`MenuWindow.DrawMovieFrame`, doc :733-736,
  method :737-767) and `784-793` (`WindowMovieSink`).

All other port citations were re-checked against this head and are exact: `WveMovieReader.cs:133-160`,
`MdecFrameDecoder.cs:174-182,190-224`, `MdecFrameTests.cs:15,338-363,373-401`,
`WveMoviePlayer.cs:95-99,114-118,131-162,172-178,232-252`, `WveDemux.cs:50-100`,
`BootMovieSequence.cs:35-60,87-107,115-120,123-136` (the `player.Play` call at :101),
`BootIntroMovieTests.cs:16,45-55,58-78,81-147,167-187`, `MovieVideoModes.cs:26-44,47-59`,
`MovieVideoModeTests.cs:8` and `FrontEndMovie.cs:52-55,71-74` (the page-conversion bit is cleared at
:72). C spot-checks against the read-only reference: boot draws at `gGameMain.c:237,239-240`,
front-end module loop at :248.

With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the Assets test-project build exited 0
(incremental: 0 warnings, 0 errors; forced non-incremental rebuilds: 27 warnings, 0 errors). Each
class named in this document was run filtered and separately
(`dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~<class>"`), none missing:
`BootIntroMovieTests` exit 0, Failed 0 / Passed 5 / Skipped 0; `MdecFrameTests` exit 0,
Failed 0 / Passed 10 / Skipped 0; `MovieVideoModeTests` exit 0, Failed 0 / Passed 14 / Skipped 0.
These are filtered runs, not the unfiltered full suite, which the lead runs at the integrated head.
The retail INTRO.WVE (11 954 388 bytes) was present, so the stored-hash comparison ran; the optional
jpsxdec PNG reference directory was absent (`FUTURECOP_JPSXDEC_REF` unset, no
`~/.hermes/cache/scratch/mdec-ref`), so `RetailIntroFramesMatchJpsxdecReferencePngs` returned without
assertions despite the zero skipped count.

Mutation witness (boot mode-4 movie entry): commenting out the `player.Play` call at
`BootMovieSequence.cs:101`, then a forced non-incremental build (exit 0, 27 warnings, 0 errors), made
the `BootIntroMovieTests` filter exit 1: Failed 2 / Passed 3 / Skipped 0.
`BootPlaysEaLogoThenIntroWithRetailFramingAndDeadlines` and
`SkipPressAbortsTheCurrentBootMovieAndLeavesTheNextOneIntact` failed, both expecting two playbacks
(Expected: 2) and observing zero (Actual: 0). Restored with
`git checkout -- src/FutureCop.Assets/BootMovieSequence.cs`; the SHA-256 before mutation and after
restore was identical:
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7` /
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7`. A forced non-incremental rebuild
exited 0 (27 warnings, 0 errors) and the same filter exited 0: Failed 0 / Passed 5 / Skipped 0. The
worktree was clean apart from this document at commit time; src/ and tests/ are byte-identical to
base.

Still open (see Open, re-checked at this head and unchanged): Kai's visual check of the boot
sequence against retail, the live movie-audio listening check (todo 286), host-device verification of
the narrow movie page path, the independent jpsxdec PNG comparison, and the full retail suite at the
delivery SHA.

## Status (2026-12-20)

Re-verified at base `87727b4efbb3f2eccd36a5d46d38321bb657c2e1`, branch `task/1220-276`
(docs-only re-verification; package 1219 and board todos 304-308 landed since the previous
re-verification). Every port file:line citation in Evidence, Task, Acceptance, Implementation
and Open was re-checked against this head and is exact; the citation re-pins left uncommitted
by the interrupted previous attempt were verified correct and kept: `WveMovieReader.cs:133-160`,
`MdecFrameDecoder.cs:174-182,190-224`, `MdecFrameTests.cs:15,338-363,373-401`,
`WveMoviePlayer.cs:95-99,114-118,131-162,172-178,232-252`, `WveDemux.cs:50-100`,
`BootMovieSequence.cs:35-60,87-107,115-120,123-136` (the `player.Play` call is at :101),
`BootIntroMovieTests.cs:16,45-55,58-78,81-147,167-187`, `MovieVideoModes.cs:26-44,47-59`,
`MovieVideoModeTests.cs:8`, `FrontEndMovie.cs:52-55,71-74` and
`tools/FcMainMenu/Program.cs:24-36,733-763,781-789` (the Open section's `StopwatchMovieClock`
fallback citation `Program.cs:30-31` lies inside the 24-36 boot block). C spot-checks against
the read-only reference: boot draws at `gGameMain.c:237,239-240`, `gDrawImageResource.c:46-61` with the
open/play/close cycle at :51-59, `gPlayVideoFile.c:113,156-227,245-309`,
`gMovieStreamDemux.c:172-189`, `gOpenVideoLayer.c:113-117` (the 0x27 -> 0x37 display-mode
derivation is `arg0 |= 0x10` at :126-134).

With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the Assets test-project build exited 0
(incremental: 0 warnings, 0 errors; forced non-incremental rebuilds: 27 warnings, 0 errors).
Each class named in this document exists and was run filtered and separately
(`dotnet test ... --no-build -m:1 --filter "FullyQualifiedName~<class>"`), none missing:
`BootIntroMovieTests` exit 0, Failed 0 / Passed 5 / Skipped 0; `MdecFrameTests` exit 0,
Failed 0 / Passed 10 / Skipped 0; `MovieVideoModeTests` exit 0, Failed 0 / Passed 14 /
Skipped 0. These are filtered runs, not the unfiltered full suite, which the lead runs at the
integrated head. The retail INTRO.WVE (11 954 388 bytes) was present, so the stored-hash
comparison ran; the optional jpsxdec PNG reference directory was absent (`FUTURECOP_JPSXDEC_REF`
unset, no `~/.hermes/cache/scratch/mdec-ref`), so `RetailIntroFramesMatchJpsxdecReferencePngs`
returned without assertions despite the zero skipped count.

Mutation witness (replays the mutation quoted in the 2026-12-18 Status block): commenting out
the `player.Play` call at `BootMovieSequence.cs:101`, then a forced non-incremental build
(exit 0, 27 warnings, 0 errors), made the `BootIntroMovieTests` filter exit 1: Failed 2 /
Passed 3 / Skipped 0. `BootPlaysEaLogoThenIntroWithRetailFramingAndDeadlines` and
`SkipPressAbortsTheCurrentBootMovieAndLeavesTheNextOneIntact` failed, both expecting two
playbacks (Expected: 2) and observing zero (Actual: 0). Restored with
`git checkout -- src/FutureCop.Assets/BootMovieSequence.cs`; the SHA-256 before mutation and
after restore was identical:
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7` /
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7`. A forced non-incremental
rebuild exited 0 (27 warnings, 0 errors) and the same filter exited 0: Failed 0 / Passed 5 /
Skipped 0. The worktree was clean apart from this document at commit time.

Still open (see Open, re-checked at this head and unchanged): Kai's visual check of the boot
sequence against retail, the live movie-audio listening check (todo 286), host-device
verification of the narrow movie page path, the independent jpsxdec PNG comparison, and the
full retail suite at the delivery SHA.

## Status (2026-12-18)

Re-verified at base `57aec567601781c6632155bc98def38c4e918e5c`. The cited port paths still
exist: `WveMovieReader.cs:90`, `MdecFrameDecoder.cs:111`, `WveMoviePlayer.cs:94-98,114-117,131-152,232-250`,
`BootMovieSequence.cs:34-59,87-106,115-119,123-135`, and `tools/FcMainMenu/Program.cs:24-35,733-787`.
The original boot draws are still at `gGameMain.c:237,239-240` and the player call is at
`gDrawImageResource.c:57`. The launcher call is inspected, not exercised by the filtered tests.
The test classes remain in `tests/FutureCop.Assets.Tests/BootIntroMovieTests.cs:16`,
`MdecFrameTests.cs:15` and `MovieVideoModeTests.cs:8`; stored hash assertions remain at
`MdecFrameTests.cs:338-361` and optional PNG assertions at `:373-399`.

With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the Assets test-project build exited 0
(27 warnings, 0 errors). Each `dotnet test ... --no-build -m:1 --filter
"FullyQualifiedName~<class>"` run exited 0: `BootIntroMovieTests` Failed 0 / Passed 5 / Skipped 0;
`MdecFrameTests` 0 / 10 / 0; `MovieVideoModeTests` 0 / 14 / 0. These are filtered runs, not a
full retail suite. The older 2- and 3-test boot counts above are historical and stale for the
current five-test class, not this base's results. The retail INTRO file was present, so the stored
hash comparison ran; the optional PNG reference directory was absent and its `[Fact]` returned
without assertions, despite the zero skipped count. The historical host C harness was not rerun.

Mutation witness: suppressing the quoted `player.Play` call in `BootMovieSequence.cs:101`, then
forcing a non-incremental build (exit 0), made `BootIntroMovieTests` exit 1: Failed 2 / Passed 3 /
Skipped 0. Both boot-play and skip tests expected two playbacks and observed zero. The source
SHA-256 before mutation and after restore was identical:
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7` /
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7`. After touching the restored
file, a forced non-incremental build exited 0 and the same filter exited 0: Failed 0 / Passed 5 /
Skipped 0. This replays the older Status mutation, not the other historical mutations above.

## Status

Re-verified at base `4288017201550d4a61e2808069977284fcbe415a`: the boot sequence resolves the two
retail files case-insensitively, plays the logo then intro via the existing reader and MDEC decoder,
and uses the mode-4 framing and player deadlines. The test-project build exited 0 (27 warnings,
0 errors). With `FC_REQUIRE_RETAIL=1`, `FC_RETAIL_DISC=$PWD/build/disc/files` and
`FUTURECOP_SLUS=$PWD/build/disc/files/SLUS_007.39`, the `BootIntroMovieTests` filter exited 0
(Failed 0 / Passed 5 / Skipped 0) and `MdecFrameTests` exited 0 (Failed 0 / Passed 10 / Skipped 0).
The latter's stored-hash retail comparison ran, but its optional PNG-comparison `[Fact]` returned
without assertions: the jpsxdec PNG directory was absent, so the reported zero skips does not mean
that comparison ran.

Mutation witness: suppressing `player.Play` in `BootMovieSequence.Run` left both movies without
presented frames; the rebuilt `BootIntroMovieTests` filter exited 1 (Failed 2 / Passed 3 / Skipped 0).
`BootPlaysEaLogoThenIntroWithRetailFramingAndDeadlines` and
`SkipPressAbortsTheCurrentBootMovieAndLeavesTheNextOneIntact` failed, both expecting two playbacks
and observing zero. After byte-identical restore (SHA256 before and after:
`30317ee4c18d303272a2ccb635ca5af3bbb8aef96157c8cf106df7ffd8089fa7`), rebuild exited 0 and the
same filter exited 0 (Failed 0 / Passed 5 / Skipped 0). These filtered checks do not replace a full
retail suite or Kai's visual check.

## Open

- Kai's visual comparison on a live host X11 window against retail remains required (EA logo, intro,
  subsequent menu, and narrow mode-`0x26` front-end clips over the converted menu surround); no live
  X11 device playtest was performed in this headless run.
- Movie audio is tracked separately in `docs/todo/286-boot-movie-audio-not-wired.md`; Kai's live
  listening check remains open. Both boot movies and front-end clips now share `FrameTickMovieClock`
  over `MovieAudio.Clock` (`Program.cs:54-71`), and when `MovieAudio.TryStart` cannot start pw-play
  the launcher skips movie playback rather than falling back to a stopwatch.
- Independent jpsxdec PNG comparisons were not exercised here because the reference directory was
  absent. Stored hash pins were exercised; they do not establish a live visual match.
- Full retail suite at the eventual delivery SHA and asset-free CI were not run in this filtered-only
  task; they remain separate verification steps.
