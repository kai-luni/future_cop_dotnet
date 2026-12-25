## Problem

A signed read of a valid text offset at `0x8000` would reject the title table and lose the second player's name. Existing low offsets and a deliberately out-of-bounds offset do not distinguish signed from unsigned decoding.

## Evidence

- PS1 `76bbd148`: `tests/host/leaf_more_harness.c:371-387` (`@leaf 80089914`, `gLookupTextString` / `func_80089914`) checks sorted names by ID, misses and entry-relative offsets. `src/game/memory-resources/gLookupTextString.c:4-12,65-89` reads `u16` offsets from the entries base. `src/game/boot-frontend/gSetupTitleScreenPlayerNames.c:52-68` resolves `0xC8` and `0xD2` on initial setup and copies names shorter than nine bytes.
- Port `b0779b5a`: `tools/FcMainMenu/MenuFlow.cs:345-356` passes the parsed lookup to `src/FutureCop.Game/PrecinctAssaultFrontEnd.cs:338-356`. `src/FutureCop.Assets/FrontEndText.cs:12-33,49-51` adds four to the unsigned offset, then validates and decodes the string.
- `git grep -nE 'gLookupTextString|0x7[Ff][Ff][Cc]|0x8000|32768' -- tests/FutureCop.Assets.Tests/FrontEndTextTests.cs tests/FutureCop.Assets.Tests/MenuFlowTests.cs` returns no matches. `FrontEndTextTests.cs:11-41` checks offsets 8/14, disc labels and invalid `0xFFFF`. In the checked `CW/FE.MIS` (1941504 bytes), the ID-1 Ctrs payload has 197 entries, maximum offset 3661; the title offsets are 802 and 811. The proposed case is synthetic, not a defect reported on that disc.

## Task

Add an asset-free test with a little-endian version-1 payload, count two, sorted IDs 200 and 210. Store `RED` and `BLUE` with NUL terminators at entries-base offsets `0x7FFC` and `0x8000`. Allocate through the second terminator. Pass the real `FrontEndText.Parse` result's `Lookup` to `SetupTitleScreenPlayerNames`, not a dictionary or canned callback. Exclude interactive name editing.

## Acceptance

- Reproduce the scratch QEMU lookup: returned offsets relative to the entries are 32764 and 32768, with first bytes `R` and `B`; ID 205 returns null. Run `leaf_more_test.sh` as well.
- Assert the full strings, missing ID and committed `PlayerName(0)` / `PlayerName(1)` values `RED` / `BLUE`, not the defaults. Retain rejection of truly invalid offsets.
- Changing only the offset read to `ReadInt16LittleEndian` must fail the new valid-table case. Restore byte-for-byte and rebuild green.
