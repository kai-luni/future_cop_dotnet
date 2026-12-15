## Problem

Setup accepts a ninth through twelfth name character. Retail edits eight glyphs and commits a terminated name, not a twelve-character string.

## Evidence

- C `src/game/gpu-2d-hud/gHandleNameEntryGrid.c:94-105` (8007ABBC; callback word at retail SLUS_007.39 address 0x8009BB00) passes length 8 with strides 8 and 9. `src/game/utilities/gInitNameEntryAlphabet.c:34-35` supplies the 64-entry alphabet.
- `src/game/gpu-2d-hud/gEncodeNameToGlyphs.c:38-52` and `tests/host/leaf_fewmore_a_harness.c:274-288` (@leaf 8007A9D0, `gEncodeNameToGlyphs`) specify first match, fallback and padding. `gDecodeGlyphsToName.c:34-46` and `tests/host/leaf_a1_harness.c:517` (@leaf 8007AA9C, `gDecodeGlyphsToName`) specify trailing-space removal and the blank-name exception.
- `tools/FcMainMenu/MenuFlow.cs:83,206,213-216,369` edits and displays PlayerName directly with a limit of 12. `git grep -niE '8007A9D0|8007AA9C|8007ABBC|EncodeNameToGlyphs|DecodeGlyphsToName' -- tests` is empty. `tests/FutureCop.Assets.Tests/MenuFlowTests.cs:745` checks PLAYERQ, below the boundary.

## Task

Use the retail name conversion at the setup edit/commit boundary. Keep keyboard entry and Backspace usable. Source the alphabet from the retail table, not a guessed ASCII range. No profile-card or font rendering work.

## Acceptance

- In the CW/FE.MIS one-player setup Name row, enter nine supported non-space characters from an empty field. Only eight fit; deleting and replacing the eighth works. Commit and reopen through the menu and verify the displayed result.
- Transfer both C codec cases including duplicate/unknown glyphs, padding after NUL, trailing spaces and all spaces becoming one space. Verify bounded writes. The live boundary test must fail with the original 12-character path.
