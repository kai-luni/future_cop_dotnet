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
- `gDrawImageResource` (`func_80089D44`, `gDrawImageResource.c:26-42`) opens the video layer with the
  mode, calls `gPlayVideoFile` (`func_80088120`, `gPlayVideoFile.c:113` — the movie player: streaming
  reader, MDEC decode, SPU audio, present) and closes the layer again when that call opened it. Its
  callers are `func_80076A2C` (EA logo and intro during boot) and `gPlayMovieClip` (`func_80082DDC`).
- Disc: `MOVIES/INTRO.WVE`, 11 954 388 bytes.
- Port: the decoders exist and are tested — `src/FutureCop.Assets/WveMovieReader.cs:90`,
  `src/FutureCop.Assets/MdecFrameDecoder.cs:111`; `tests/FutureCop.Assets.Tests/MdecFrameTests.cs:346`
  asserts `INTRO.WVE` has 838 frames and compares stored hashes for the fixture frames, and the
  jpsxdec reference PNGs are matched for chunks 0 / 100 / 400 (`MdecFrameTests.cs:24`). There is no
  player: no timed
  playback, no movie audio stream, no boot screen. `grep -rn "EA_LOGO\|Intro\.wve\|EaLogo" src tools`
  returns nothing. `docs/todo/270` `## Open` already records that `.wve` playback is unported for
  every front-end movie (boot intro, attract clips, `cwrules.wve`, mission briefings).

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

- `src/FutureCop.Assets/WveMoviePlayer.cs` — timed player over the ported demux loop (`WveDemux`,
  func_800879DC) with a bounded reader stream (gMovieStreamReserve func_80089404), the existing
  `WveVlcTable` / `WveBlockDecoder` / `MdecFrameDecoder` (no second decoder), `FrameDeadline`
  matching gMovieFrameDeadline (func_80086F58): `index << 10` when the audio-state mode word
  (`gMovieDestStrideB`, 0x800 for the wide layer) is not 1, else `index * 0x271000 / 0xBB5`.
  Frames are decoded, held until `ClockRead() >= Deadline(index)` and then presented
  (gMovieStreamDemux.c:172-189). One instance plays one file, so `gPlayMovieClip` can drive it.
- `src/FutureCop.Assets/BootMovieSequence.cs` — gGameMain.c:237-240 order: `Ea_logo.fsv` (D_80011E3C,
  mode 4, x 0, y 0, width/height args 0x140/0xF0) then `Movies\` + `Intro.wve` (D_8009F3D0 +
  D_80011E48, mode 4, x 0, y 0x18, args 0x140/0xC0), resolved case-insensitively under the extracted
  disc. Each draw is a full gDrawImageResource cycle (open layer for mode 4, play, close;
  gDrawImageResource.c:51-59). Both disc files are the same .WVE chunk container (EA_LOGO.FSV: 75
  MDEC frames 320x224, INTRO.WVE: 838 MDEC frames 320x192).
- `tools/FcMainMenu/Program.cs` — the launcher runs `BootMovieSequence.Run` on the disc root derived
  from the validated FE.MIS (disc/CW/FE.MIS -> disc) before the menu loop and before menu audio
  starts; `MenuWindow.DrawMovieFrame` presents each 320-wide frame at 2x in the 640x480 window at the
  retail y coordinate (0 / 0x18). The clock is `StopwatchMovieClock` at 25600 ticks/s.
- `tests/FutureCop.Assets.Tests/BootIntroMovieTests.cs` — `[RetailFact]` drives the production
  `BootMovieSequence.Run` with the real disc files and a deterministic clock: asserts the two draw
  requests (order, mode 4, y 0 / 0x18, caller width/height args), 75 + 838 presented frames at
  320x224 / 320x192, presented clock == `index << 10` for every frame of both movies, and the stored
  jpsxdec pins (golden/mdec-frame.vectors REF rows) for INTRO chunks 0 / 100 / 400. A plain `[Fact]`
  checks `FrameDeadline` against func_80086F58 (both branches).
- Mutation proof: removed the intro draw from `BootMovieSequence.Requests()` ->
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

- `src/FutureCop.Assets/MovieVideoModes.cs` and `WveMoviePlayer.Play` — the conversion branches of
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

## Status

Video path and boot order delivered and tested on the production boot path; the audio stream is
tracked in `docs/todo/286-boot-movie-audio-not-wired.md` and Kai's visual check remains open (not
marked done).

## Open

- Movie audio: moved to `docs/todo/286-boot-movie-audio-not-wired.md` (the 19 / 210 pushed chunks of
  `EA_LOGO.FSV` / `INTRO.WVE`, the retail pushes, the SPU ring/voice wiring and the audio clock).
- Conversion/mask arithmetic and the player bridge for the 0x26/0x27 variants are implemented as
  described above. A `gPlayMovieClip` caller now exists in `src/FutureCop.Assets/FrontEndMovie.cs`
  (todo 270). What is still missing is a host `IMovieVideoSurface` implementation: actual
  narrow-movie page selection, duplication and on-screen presentation remain unverified until that
  host bridge exists.
- Kai's visual check of the boot sequence (EA logo then Intro.wve, then the menu) is still required.
