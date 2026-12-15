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
the timed WVE/MDEC player (including its audio stream) behind it. Reuse `WveMovieReader` /
`MdecFrameDecoder`; do not add a second decoder. Attract movies and the mission-briefing movies that
`gPlayMovieClip` reaches are not part of this entry, so the transport the boot path needs must be one
`gPlayMovieClip` can call later without rework.

## Acceptance

- At game start the port shows `EA_LOGO.FSV` then plays `Movies\\Intro.wve`, with the retail framing
  (`gGameMain.c:237-240`: mode 4, logo at y 0, intro at y 0x18) and the retail frame timing and audio;
  the menu appears after the movie ends.
- Decoder output for the played frames matches the jpsxdec reference (existing `MdecFrameTests`
  pins) and the player's timing is covered by a test on the production boot path, not a mock.
- A mutation proof for the new play path (movie call disabled) fails the test; restored
  byte-identically and rebuilt green. Kai's visual check of the boot sequence agrees with retail.
