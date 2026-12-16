## Status

Code/evidence Acceptance bullets settled; only Kai's visual check of the menu remains open (kept todo).

## Problem

The menu in `tools/FcMainMenu` showed only text on a flat colour; retail's front-end draws a background
picture behind the menus. Reported by Kai, 2026-12-15: "background picture in the menu missing?".

## Evidence (pinned draw)

- Retail per-frame menu draw: `gUpdateAndDrawFrontEndMenu` (`func_80078DD0`,
  `src/game/boot-frontend/gUpdateAndDrawFrontEndMenu.c:371` `func_800826A0();`, jal at
  `asm/us/main.s:122589` address `0x80079CA8`). `func_800826A0` (`asm/us/main.s:132416-132424`, 3 loads
  of `D_8009F874`/`D_8009F875`) falls through into `gComposeScreenSlices` (`func_800826AC`,
  `asm/us/main.s:132425`, `src/game/gpu-2d-hud/gComposeScreenSlices.c`).
- Backdrop index: `gActivateMenuPanel.c:83` copies descriptor +3 into `D_8009F875` (gMenuBackdropIndex)
  and +4 into `D_8009F876` (upload flag); `gSetupFrontEndMenus.c:159-162` sets the main descriptor
  `D_800A3808` (`gMenuDescriptor`) unk03 = 1, and `gInitMenuDescriptor.c:58` leaves unk04 = 0. So the
  main menu composes descriptor 1 with upload mode 0.
- Descriptor 1 of `D_8009B32C` (`asm/us/main.s:162122-162140`, retail `0x8009B338`): word 0 =
  `0x01000002` (count 2, two-pass 0, dim flag 1), block ids 3 and 4 (`+4` = 3, `+8` = 4).
- `gComposeScreenSlices.c:91-108` uploads block 3 through `func_800861E4` at VRAM `(0x140, 0)` and block 4
  at `(0x140, 0x100)`; `gComposeScreenSlices.c:120-167` emits two 160x240 textured sprites at `(0,0)` and
  `(0xA0,0)` with tpages `0x105`/`0x115`, modulation `0x60` (dim flag 1; `0x80` otherwise).
- Blocks: `CW/FE.MIS` streamed `Cmdc` records (record tag offsets: block 3 at `0xFCE8` = 64744, block 4 at
  `0x13A9C` = 80540); each payload is `func_800861E4`'s input (u16 width 160, u16 height 256, then the
  `func_80089BBC` block stream). Mode 0 selects `gMovieSetScaleMode(0)` (`gMovieSetScaleMode.c:52-58`) and
  `gMdecStartDecode(..., 2)` sets MDEC command bit 27 (15-bit output) and bit 25 (mask bit 0x8000,
  `asm/us/main.s:155996-156022`).

## Implementation

- `src/FutureCop.Assets/FrontEndBackdrop.cs`: `Descriptors` = `D_8009B32C` verbatim; `TryLoad`/`FromMis`
  read the streamed `Cmdc` blocks through `MisFile.ReassembleStreamedPayload`, decode them with
  `WveVlcTable.BuildDefault()` + `WveBlockDecoder` + `MdecFrameDecoder` (the existing MDEC path), convert
  to 15-bit masked texels as mode 0, compose the 320x240 screen (blocks 3 left, 4 right), and
  `RenderMenuFrame` fills flat `0x10182e` then draws the backdrop doubled to 640x480 with the `0x60`
  modulation. Two-pass descriptors (a != 0) are rejected, not guessed.
- `tools/FcMainMenu/Program.cs`: loads the backdrop from the validated `FE.MIS` and reports it through
  `MenuWindow.Draw` -> `FrontEndBackdrop.RenderMenuFrame`; the flat fill remains the no-archive fallback.
- `tests/FutureCop.Assets.Tests/FrontEndBackdropPictureTests.cs`: `[RetailFact]` renders the 640x480 menu
  frame through `RenderMenuFrame` and compares all 307 200 pixels against blocks 3/4 independently decoded
  from `CW/FE.MIS`, plus a `[Fact]` for the null (flat-fill) path and `TryLoad(null)`/missing file.

## Verification

- Mutation: `if (backdrop != null) backdrop.Draw(rgb);` replaced by a comment in
  `src/FutureCop.Assets/FrontEndBackdrop.cs` (file sha256 before/after
  `6c399872cc84eed9381d2a34c8994d3a9ae279e1b21b1ebe08c670958ada6726`), rebuild, filtered run:
  `Failed: 1, Passed: 1, Skipped: 0` (expected `(49,42,49)`, actual flat fill `(16,24,46)`). Restored
  byte-identically (`sha256sum -c` OK), rebuilt, filtered: `Failed: 0, Passed: 2, Skipped: 0`.
- Full retail suites from this worktree: Assets `Failed: 0, Passed: 5294, Skipped: 0`; Gpu
  `Failed: 0, Passed: 144, Skipped: 0`.

## Open

- Kai's visual check of the launcher menu against retail (in-game playtest bullet) is not done here.
- Only the single-pass backdrop descriptors (`D_8009B32C` entries with two-pass flag 0, including the
  main menu 1) are composed; entries with a != 0 (loadout/mission-select two-pass layouts) are not ported.
